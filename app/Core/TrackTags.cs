namespace HtpcPlayer.Core;

/// <summary>
/// The tags a song's albums can be listed and sorted by (the desktop library's tabs, "Sort by a tag…"): their keys, and a
/// song's value of each.
/// </summary>
public static class TrackTags
{
    /// <summary>Every tag that can be picked (a tab, a sort), in the order they're offered.</summary>
    public static readonly string[] All =
    {
        "genre", "year", "decade", "artist", "albumartist", "composer", "period", "work", "section", "opus", "work_key", "composed",
        "conductor", "orchestra", "soloists", "choir", "release_type", "media_type", "disc_name",
        "soundtrack_type", "soundtrack_for", "franchise",
    };

    /// <summary>A song's value of a tag ("" when it has none; the period isn't a song's: it's its composer's).</summary>
    public static string Value(LibTrack t, string tag) => tag switch
    {
        "genre" => t.Genre,
        "year" => YearOf(t.Year),
        "decade" => YearOf(t.Year) is { Length: 4 } y ? y[..3] + "0s" : "",
        "artist" => t.Artist,
        "albumartist" => t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist,
        "composer" => t.Composer,
        "work" => t.Work,
        "section" => t.Section,
        "opus" => t.Opus,
        "work_key" => t.WorkKey,
        "composed" => t.Composed,
        "conductor" => t.Conductor,
        "orchestra" => t.Orchestra,
        "soloists" => t.Soloists,
        "choir" => t.Choir,
        "release_type" => t.ReleaseType,
        "media_type" => t.MediaType,
        "disc_name" => t.DiscName,
        "soundtrack_type" => t.SoundtrackType,
        "soundtrack_for" => t.SoundtrackFor,
        "franchise" => t.Franchise,
        _ => "",
    };

    /// <summary>An album's value of a tag, for sorting: its first song's that has one.</summary>
    public static string AlbumValue(AlbumInfo album, string tag)
    {
        foreach (LibTrack t in album.Tracks)
        {
            string v = Value(t, tag).Trim();
            if (v.Length > 0) return v;
        }
        return "";
    }

    public static string YearOf(string year) => year.Length >= 4 && year[..4].All(char.IsDigit) ? year[..4] : "";
}
