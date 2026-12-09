namespace HtpcPlayer.Core;

/// <summary>
/// Lyra (music) and Atlas (films and shows) are the same program. Atlas is built with MOVIES defined (build.ps1 publishes it as
/// Atlas.exe, with its own icon); running Lyra.exe with --movies does the same for testing.
/// In movie mode: no MusicBee, no Now Playing or music screens; the home screen is the video library (movies, TV shows, anime),
/// and the settings and library live in %AppData%\HtpcMovies.
/// </summary>
public static class AppMode
{
    public static readonly bool Movies =
#if MOVIES
        true ||
#endif
        Environment.GetCommandLineArgs().Any(a => a.Equals("--movies", StringComparison.OrdinalIgnoreCase));

    public static string Name => Movies ? "Atlas" : "Lyra";

    /// <summary>Folder name in %AppData%, and the base of the names that keep one copy of each app running.</summary>
    public static string Id => Movies ? "HtpcMovies" : "HtpcPlayer";
}
