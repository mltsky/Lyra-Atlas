namespace HtpcPlayer.Core.Listening;

/// <summary>
/// Lyra's own Last.fm API account, so that a person only signs in with their user name and password (the Last.fm key and secret
/// rows of the settings go away). Register it once at https://www.last.fm/api/account/create (any name, e.g. "Lyra") and put the
/// two values here before building. Empty: each person uses their own key and secret, as before (Settings › Listening › Last.fm).
/// A key put here is the app's, not the person's: the password is never kept, only the session key Last.fm gives back.
/// </summary>
public static class LastFmApp
{
    public const string Key = "";
    public const string Secret = "";

    /// <summary>The app brings its own key.</summary>
    public static bool Present => Key.Length > 0 && Secret.Length > 0;
}
