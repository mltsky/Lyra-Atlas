using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// The floating lyrics (Settings › Lyrics › Floating lyrics): the line being sung on its own over everything else, dragged
// anywhere and left there. Its shortcut works from anywhere in Windows; a right click on the words closes it.
public partial class MainWindow
{
    private readonly GlobalHotkey floatingLyricsHotkey = new(0x464C);
    private FloatingLyricsWindow? floatingLyrics;

    private void InitFloatingLyrics()
    {
        floatingLyricsHotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(ToggleFloatingLyrics));
        ApplyFloatingLyricsHotkey();
    }

    private void ApplyFloatingLyricsHotkey()
    {
        floatingLyricsHotkey.Unregister();
        if (AppMode.Movies || string.IsNullOrWhiteSpace(config.FloatingLyricsHotkey)) return;
        if (!floatingLyricsHotkey.Register(this, config.FloatingLyricsHotkey))
        {
            CrashLog.Mark("floating lyrics shortcut not registered: " + config.FloatingLyricsHotkey);
            ShowToast(loc.Format("mini.hotkey_failed", config.FloatingLyricsHotkey));
        }
    }

    void Screens.IScreenHost.ToggleFloatingLyrics() => ToggleFloatingLyrics();

    void Screens.IScreenHost.ApplyFloatingLyrics()
    {
        ApplyFloatingLyricsHotkey();
        RepaintFloatingLyrics();
    }

    /// <summary>The floating lyrics shown, or closed when they are already there (the shortcut does both).</summary>
    private void ToggleFloatingLyrics()
    {
        if (floatingLyrics is { IsVisible: true })
        {
            floatingLyrics.Close();
            return;
        }
        floatingLyrics = new FloatingLyricsWindow(this);
        floatingLyrics.Closed += (_, _) => floatingLyrics = null;
        floatingLyrics.ShowSaved();
    }

    /// <summary>Their look changed in the settings while they are open.</summary>
    private void RepaintFloatingLyrics() => floatingLyrics?.Paint();
}
