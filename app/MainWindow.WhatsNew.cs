using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// "What's new": after an update, the first start shows the notes of the versions since the last one used (a card over the
// TV window, or over the desktop window when the app starts in the desktop mode). The settings open it any time.
// A first install shows nothing (there's nothing "new" yet): it only remembers the version.
public partial class MainWindow
{
    private ChangelogView? tvWhatsNew;
    private bool whatsNewChecked;
    private readonly DateTime whatsNewSince = DateTime.UtcNow;

    /// <summary>On the window's tick: once the start is over (the splash gone, a window shown), checks for an update once.</summary>
    private void CheckWhatsNew()
    {
        if (whatsNewChecked) return;
        if (splashActive || desktopSplash != null || DateTime.UtcNow - whatsNewSince < TimeSpan.FromSeconds(1.5)) return;
        bool tvShown = IsVisible && WindowState != WindowState.Minimized && !MiniVisible;
        if (!tvShown && !DesktopVisible) return;
        whatsNewChecked = true;

        string seen = config.LastSeenVersion ?? "";
        if (seen == BuildId) return;
        config.LastSeenVersion = BuildId;
        config.Save();
        if (config.CreatedNow || !config.ShowWhatsNew) return;   // (a first install: nothing to tell)

        // (from a version before this card existed: its own notes only)
        List<ChangelogRelease> releases = seen.Length == 0 ? Changelog.Latest(BuildId, 1) : Changelog.Since(seen, BuildId);
        if (releases.Count > 0)
            ShowWhatsNew(releases, seen.Length == 0 ? loc.Format("whatsnew.version", BuildId) : loc.Format("whatsnew.updated", seen, BuildId));
    }

    /// <summary>The latest versions' notes (the settings' "What's new").</summary>
    void IScreenHost.ShowWhatsNew() => ShowWhatsNew(Changelog.Latest(BuildId), loc.Format("whatsnew.version", BuildId));

    private void ShowWhatsNew(List<ChangelogRelease> releases, string sub)
    {
        if (DesktopVisible && desktopWindow != null)
        {
            desktopWindow.ShowWhatsNew(releases, loc["whatsnew.title"], sub, loc["whatsnew.hint_desktop"], loc["whatsnew.close"]);
            return;
        }
        if (menuPopup.IsOpen) menuPopup.Close();
        if (tvWhatsNew == null)
        {
            tvWhatsNew = new ChangelogView();
            Panel.SetZIndex(tvWhatsNew, 950);
            WindowRoot.Children.Add(tvWhatsNew);
            tvWhatsNew.Closed += () => { RefreshHints(); Keyboard.Focus(this); };
        }
        ScreenTheme t = screenTheme;
        Color fill = t.PanelFill;
        ChangelogView.Palette palette = new(
            new SolidColorBrush(Color.FromArgb(0xF4, fill.R, fill.G, fill.B)),
            t.TextBrush, t.SecondaryBrush, t.DimBrush, t.AccentBrush,
            new SolidColorBrush(Color.FromArgb(0x26, t.Text.R, t.Text.G, t.Text.B)),
            t.Font, t.TitleFont, 1.22, 22);
        tvWhatsNew.Open(releases, loc["whatsnew.title"], sub, loc["whatsnew.hint_tv"], loc["whatsnew.close"], palette);
    }

    /// <summary>"What's new" open in the TV mode takes the controller's and the remote's actions.</summary>
    private bool WhatsNewTakes(InputAction action) => tvWhatsNew is { IsOpen: true } && tvWhatsNew.HandleAction(action);
}
