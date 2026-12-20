namespace HtpcPlayer.Core;

/// <summary>
/// How long the app's animations last. Each mode can have them turned off (Settings › Look › Animations, and the mini
/// player's own switch): then every length here is zero, so an animation jumps straight to its end — what it animates
/// still ends up right, it just doesn't move on the way.
/// </summary>
public static class Motion
{
    /// <summary>The desktop window's animations (Settings › Look).</summary>
    public static bool Desktop { get; set; } = true;

    /// <summary>The TV mode's animations.</summary>
    public static bool Tv { get; set; } = true;

    /// <summary>The mini player's (its own switch, as before).</summary>
    public static bool Mini { get; set; } = true;

    // (one millisecond, not none: an animation that repeats for ever and lasts no time at all spins)
    private static readonly TimeSpan None = TimeSpan.FromMilliseconds(1);

    public static TimeSpan Ms(double ms, bool on) => on ? TimeSpan.FromMilliseconds(ms) : None;

    public static TimeSpan Sec(double seconds, bool on) => on ? TimeSpan.FromSeconds(seconds) : None;

    // each mode's own, so a file says which it belongs to
    public static TimeSpan DeskMs(double ms) => Ms(ms, Desktop);

    public static TimeSpan DeskSec(double seconds) => Sec(seconds, Desktop);

    public static TimeSpan TvMs(double ms) => Ms(ms, Tv);

    public static TimeSpan TvSec(double seconds) => Sec(seconds, Tv);

    public static TimeSpan MiniMs(double ms) => Ms(ms, Mini);

    public static TimeSpan MiniSec(double seconds) => Sec(seconds, Mini);
}
