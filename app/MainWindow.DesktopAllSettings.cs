using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The desktop settings' "More" tab: the app's own settings that aren't about the TV or mini screens (General, Library and
// search, Tags and files, MusicBee, Add-ons, Sharing, Player, Videos, Advanced), from the same rows as the TV mode's.
// A row with a value changes right there; a row that opens something (a tool, a list, a box to type in) goes to the TV mode's
// settings, on that row.
public partial class MainWindow
{
    private static readonly string[] DesktopSettingCategories =
    {
        "settings.cat.general", "settings.cat.libsearch", "settings.cat.tagfiles", "settings.cat.musicbee", "settings.cat.addons",
        "settings.cat.sharing", "settings.cat.player", "settings.cat.videos", "settings.cat.advanced",
    };

    IReadOnlyList<DesktopSettingGroup> IDesktopHost.AllSettings()
    {
        List<DesktopSettingGroup> groups = new();
        foreach (SettingCategory c in categories.Where(c => DesktopSettingCategories.Contains(c.TitleKey)))
            AddGroup(c, c, loc[c.TitleKey]);
        return groups;

        void AddGroup(SettingCategory top, SettingCategory c, string title)
        {
            DesktopSettingGroup g = new(title, new List<DesktopSettingItem>());
            groups.Add(g);
            for (int i = 0; i < c.Rows.Count; i++)
            {
                SettingRow r = c.Rows[i];
                if (r.IsHeader)
                {
                    g.Items.Add(new DesktopSettingItem(loc[r.LabelKey], "", () => "", null, null, Header: true));
                    continue;
                }
                if (r.IsSub && r.Sub != null)
                {
                    AddGroup(top, r.Sub, title + "  ›  " + loc[r.LabelKey]);
                    continue;
                }
                string help = loc.Has(r.LabelKey + ".help") ? loc[r.LabelKey + ".help"] : "";
                int index = i;
                SettingCategory where = c;
                Action? open = r.Activate == null ? null : () => OpenTvSettingRow(top, where, index);
                Action<int>? change = r.Activate == null && r.Change != null
                    ? d => { r.Change!(d); config.Save(); RefreshAll(); }
                    : null;
                g.Items.Add(new DesktopSettingItem(loc[r.LabelKey], help, r.Value, change, open));
            }
        }
    }

    private bool desktopRowRun;   // a setting's row runs from the desktop window (its menus show there)

    /// <summary>A row run from the desktop window: its menus and text boxes show there; only a row that needs a TV
    /// screen switches to TV mode (to the settings, on that row).</summary>
    private void OpenTvSettingRow(SettingCategory top, SettingCategory where, int index)
    {
        if (DesktopVisible && where.Rows[index].Activate is Action run)
        {
            desktopRowRun = true;
            try { run(); }
            finally { desktopRowRun = false; }
            return;
        }
        ((IDesktopHost)this).SwitchToTv();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Navigate(ScreenId.Settings);
            categoryIndex = Math.Max(0, categories.IndexOf(top));
            subCategory = where.Parent != null ? where : null;
            where.Selected = index;
            inOptions = true;
            RenderCategory();
            RefreshSettings();
            where.Rows[index].Activate?.Invoke();
            RefreshSettings();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }
}
