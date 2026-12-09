using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The quick search (Settings › General › Quick search): its shortcut, from anywhere in Windows, opens a search bar over
// everything; what's chosen plays, goes to the queue, or opens in the app.
public partial class MainWindow
{
    private readonly GlobalHotkey quickHotkey = new(0x5153);
    private QuickSearchWindow? quickSearch;

    private void InitQuickSearch()
    {
        quickHotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(OpenQuickSearch));
        ApplyQuickSearchHotkey();
    }

    private void ApplyQuickSearchHotkey()
    {
        quickHotkey.Unregister();
        if (AppMode.Movies || string.IsNullOrWhiteSpace(config.QuickSearchHotkey)) return;
        if (!quickHotkey.Register(this, config.QuickSearchHotkey))
        {
            CrashLog.Mark("quick search shortcut not registered: " + config.QuickSearchHotkey);
            ShowToast(loc.Format("mini.hotkey_failed", config.QuickSearchHotkey));
        }
    }

    void IScreenHost.ApplyQuickSearchHotkey() => ApplyQuickSearchHotkey();

    /// <summary>The quick search opened (or closed, when it's open: the shortcut toggles it).</summary>
    private void OpenQuickSearch()
    {
        if (quickSearch is { IsVisible: true })
        {
            quickSearch.Close();
            return;
        }
        if (!library.Loaded) library.EnsureLoaded(client);
        quickSearch = new QuickSearchWindow(this, text =>
        {
            // shown in the app: the desktop mode's search when it's the one in use, else the mini player's
            if (DesktopVisible && desktopWindow != null)
            {
                desktopWindow.Activate();
                desktopWindow.Search(text);
            }
            else ShowMini(text);
        });
        quickSearch.Closed += (_, _) => quickSearch = null;
        quickSearch.ShowOnMouseScreen();
    }
}
