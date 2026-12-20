using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcVideo.Ui;

/// <summary>
/// A film's title as Media Center shows it: the main name big, then " · " and the other name (smaller and thinner), then
/// " · " and the year (the same size as the other name, bolder). 幻の光 · Maborosi · 1995
/// </summary>
public static class TitleRuns
{
    public static void Fill(TextBlock target, string main, string? second, int? year, double size)
    {
        target.Inlines.Clear();
        target.Inlines.Add(new Run(main));
        double small = Math.Round(size * 0.56);
        if (!string.IsNullOrWhiteSpace(second))
            target.Inlines.Add(new Run("  ·  " + second) { FontSize = small, FontWeight = FontWeights.Light });
        if (year is int y)
            target.Inlines.Add(new Run("  ·  " + y) { FontSize = small, FontWeight = FontWeights.SemiBold });
    }
}

/// <summary>The commands the video screens understand. Each app turns its keys and controller buttons into these.</summary>
public enum VCmd
{
    Up, Down, Left, Right, Accept, Back, Options, Info,
    PlayPause, Prev, Next, SeekBack, SeekForward, PageUp, PageDown,
    VolumeUp, VolumeDown, Mute, Stop, Search,
    Details,   // the full information of the entry under the cursor
}

/// <summary>Colours and font of the video screens (each app passes its theme's).</summary>
public sealed class VideoStyle
{
    public Brush Text { get; init; } = Brushes.White;
    public Brush Secondary { get; init; } = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255));
    public Brush Dim { get; init; } = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255));
    public Color Accent { get; init; } = Color.FromRgb(0x3A, 0x8D, 0xFF);
    public Color Panel { get; init; } = Color.FromArgb(0xF0, 0x16, 0x16, 0x1C);
    public FontFamily Font { get; init; } = new("Segoe UI");
    public FontFamily TitleFont { get; init; } = new("Segoe UI Light");
    public double TitleSize { get; init; } = 40;
    public double MarginX { get; init; } = 80;
    public int PosterRadius { get; init; } = 6;

    // the app's menu card (so the player's menus look like every other menu)
    public Color PanelStroke { get; init; } = Color.FromArgb(0x30, 255, 255, 255);
    public double PanelRadius { get; init; } = 14;
    public double RowRadius { get; init; } = 8;
    public double CardOpacity { get; init; } = 0.92;
    public bool HeaderUppercase { get; init; }

    /// <summary>The app's icon (from its icon pack) for "play", "pause", "prev", "next", "volume"... Null: none in the pack.</summary>
    public Func<string, double, FrameworkElement?>? Icon { get; init; }

    /// <summary>Round or square ends on the progress and volume bars (the app's option).</summary>
    public bool RoundBars { get; init; } = true;

    /// <summary>The app's highlight of the chosen row (bar, fill, glow...: whatever the theme uses). Null: a simple one.</summary>
    public Action<Border, bool>? Mark { get; init; }

    /// <summary>The app's button picture for a command (the controller's or the keyboard's, as last used). Null: a text pill.</summary>
    public Func<VCmd, double, FrameworkElement?>? Glyph { get; init; }

    /// <summary>Where the app shows its button guide: left | center | right; and whether it shows one at all.</summary>
    public string HintAlign { get; init; } = "left";
    public bool ShowHints { get; init; } = true;

    /// <summary>A name's romanization (Japanese, Korean... artists), as the app shows it on its artist tab. Null: none / off.</summary>
    public Func<string, string?>? Romanize { get; init; }
    public bool RomanParens { get; init; }

    public Color SecondaryColor => Secondary is SolidColorBrush b ? b.Color : Color.FromArgb(0xB0, 255, 255, 255);

    public Brush AccentBrush => new SolidColorBrush(Accent);
    public Brush Highlight => new SolidColorBrush(Color.FromArgb(0x38, Accent.R, Accent.G, Accent.B));
}

/// <summary>A row of a menu: an action, or a value changed with ←/→.</summary>
public sealed class MenuEntry
{
    public string Label { get; init; } = "";
    public Func<string>? Value { get; init; }
    public Action? Activate { get; init; }
    public Action<int>? Change { get; init; }
    public bool KeepOpen { get; init; }
    public bool Selected { get; init; }   // shown with a check mark (the current track, title...)
    public string? Detail { get; init; }
    public bool Hidden { get; init; }      // left out of the menu (e.g. a setting the other app does not use)
    public bool IsBack { get; init; }      // "‹ Back" of a sub-menu: Back (B / Esc) runs it too, instead of closing
    public bool Sub { get; init; }         // opens a sub-menu: drawn like the settings' sub-menus (accent color, arrow, indent)

    public static MenuEntry Act(string label, Action action, string? detail = null, bool selected = false) =>
        new() { Label = label, Activate = action, Detail = detail, Selected = selected };

    /// <summary>An entry that opens a sub-menu.</summary>
    public static MenuEntry Group(string label, Action open, string? detail = null) =>
        new() { Label = label.TrimEnd('…'), Activate = open, Detail = detail, Sub = true };
}

/// <summary>What the shared video screens ask of the app that shows them.</summary>
public interface IVideoUiHost
{
    VideoStyle Style { get; }
    VideoLibrary Library { get; }
    bool PadActive { get; }

    void ShowMenu(string title, IReadOnlyList<MenuEntry> items, int selected = 0);

    /// <summary>Menu headers name the kind ("Show options") instead of the item (Settings › Menus).</summary>
    bool MenuHeaderKind { get; }
    /// <summary>The kind's header says "options" ("Show options" instead of "Show").</summary>
    bool OptionsWord { get; }
    void ShowTextEntry(string title, string initial, Action<string> accept);
    void Toast(string text);

    /// <summary>Opens the folder browser; chosen gets the folder (or file, when files are allowed: videos, or these extensions).</summary>
    void Browse(string title, bool files, Action<string> chosen, string[]? extensions = null);

    /// <summary>Pictures to choose from (covers, backdrops); picked gets the index.</summary>
    void ShowImageChoice(string title, IReadOnlyList<(string Label, BitmapSource Image)> items, Action<int> picked, bool wide);

    /// <summary>Opens the player. part = which part; title = DVD title (-1 = ask / main); resume = start where it stopped.</summary>
    void Play(VideoItem item, int part, int title, bool resume);

    /// <summary>The video screens changed what their hints should say.</summary>
    void HintsChanged();

    /// <summary>The app has a music library to link videos to (Music Player).</summary>
    bool CanLinkSongs { get; }

    /// <summary>Lets the user search the music library and link songs to the video.</summary>
    void LinkSongs(VideoItem item);

    /// <summary>Links videos to songs whose artist and title match the video's; returns how many were linked.</summary>
    int AutoLinkSongs(IReadOnlyList<VideoItem> items);

    /// <summary>The artists of the music library (Music Player), to pick a video's artist from. Empty: none.</summary>
    IReadOnlyList<string> LibraryArtists();

    /// <summary>The artist's own background picture (the one the music player shows for them), saved as a file; null: none.</summary>
    Task<string?> ArtistBackdropAsync(string artist);

    /// <summary>The artist's picture in the music library (its artist page's photo), saved as a file; null: none.</summary>
    Task<string?> ArtistThumbAsync(string artist);

    /// <summary>
    /// The picture the music library already has for the artist, as a file, without downloading anything: the same one the
    /// other modes show on their artist tiles (wide: its background). Null outside the music player, or when there is none.
    /// </summary>
    string? ArtistPictureFile(string artist, bool wide);

    /// <summary>Plays the video and starts choosing a frame of it for its cover.</summary>
    void PlayToPickFrame(VideoItem item, bool wide);

    /// <summary>Changes how a name is romanized (the same place as the music library's "Edit romanization").</summary>
    void EditRomanization(string name);

    /// <summary>Opens the Kodi import (a Kodi folder or a Kodi video library export).</summary>
    bool IsMusicApp { get; }
}

/// <summary>
/// Texts of the video screens. English is built in; an app can supply translations (Music Player reads them
/// from its language files, with the "vid." prefix).
/// </summary>
public static class VideoText
{
    public static Func<string, string?>? Lookup { get; set; }

    public static string T(string key, string english)
    {
        string? t = Lookup?.Invoke(key);
        return string.IsNullOrEmpty(t) ? english : t;
    }

    public static string F(string key, string english, params object[] args)
    {
        try { return string.Format(T(key, english), args); }
        catch (FormatException) { return english; }
    }
}

/// <summary>Loads pictures from disk without locking the file, shrunk to the size they are shown at.</summary>
public static class ImageLoader
{
    private static readonly Dictionary<string, WeakReference<BitmapSource>> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapSource? Load(string? path, int decodeWidth)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string key = path + "|" + decodeWidth;
        lock (Cache)
            if (Cache.TryGetValue(key, out WeakReference<BitmapSource>? weak) && weak.TryGetTarget(out BitmapSource? hit)) return hit;
        try
        {
            if (!File.Exists(path)) return null;
            BitmapImage image = new();
            using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = decodeWidth;
                image.StreamSource = stream;
                image.EndInit();
            }
            image.Freeze();
            lock (Cache) Cache[key] = new WeakReference<BitmapSource>(image);
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Loads in the background, then calls back on the interface thread.</summary>
    public static void LoadAsync(string? path, int decodeWidth, DependencyObject owner, Action<BitmapSource?> done)
    {
        if (string.IsNullOrEmpty(path))
        {
            done(null);
            return;
        }
        Task.Run(() => Load(path, decodeWidth)).ContinueWith(t =>
            owner.Dispatcher.BeginInvoke(new Action(() => done(t.IsCompletedSuccessfully ? t.Result : null))));
    }

    public static void Forget(string? path)
    {
        if (path == null) return;
        lock (Cache)
            foreach (string k in Cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                Cache.Remove(k);
    }
}
