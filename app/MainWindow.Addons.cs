using System.Diagnostics;
using System.IO;
using System.Windows;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// Add-ons: plugins (ações nos menus) e o gerenciador de temas, pacotes de sons, pacotes de ícones e plugins
// (instalar de .zip ou pasta, arrastar e soltar, usar, apagar ou esconder).
public partial class MainWindow
{
    private void InitAddons()
    {
        PluginService.Reload();

        // arrastar um .zip ou uma pasta para a janela instala (o tipo é detectado)
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
            e.Handled = true;
            DropFiles(paths);   // (music to the new-music folder, add-ons installed)
        };
    }

    // ================================================================ plugins nos menus

    public List<PopupItem> PluginItems(PluginContext context)
    {
        List<PopupItem> items = new();
        foreach ((PluginInfo plugin, PluginAction action) in PluginService.ActionsFor(context))
        {
            PluginInfo p = plugin;
            PluginAction a = action;
            items.Add(new PopupItem { Label = PluginService.TitleOf(a, loc.Language), Activate = () => RunPlugin(p, a, context) });
        }
        return items;
    }

    private void RunPlugin(PluginInfo plugin, PluginAction action, PluginContext context)
    {
        try
        {
            string message = PluginService.Run(plugin, action, context);
            if (!string.IsNullOrWhiteSpace(message)) ShowToast(message);
        }
        catch (Exception ex)
        {
            CrashLog.Write("plugin " + plugin.Manifest.Id, ex);
            ShowToast(loc.Format("addons.plugin_error", plugin.Manifest.Name + ": " + ex.Message));
        }
    }

    /// <summary>Opções da faixa que está tocando (botão Options / Select / O): nota, favorito, banir e ações dos plugins.</summary>
    private void OpenNowPlayingOptions()
    {
        if (state.Track is not TrackInfo track) return;

        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["library.track_rating"], Activate = OpenRatePopup },
            new PopupItem
            {
                Label = loc["library.track_favorite"],
                Value = () => HeartStyle.Glyph(state.Track?.Favorite == true),
                KeepOpen = true,
                Change = _ => ToggleFavorite(),
                Activate = ToggleFavorite,
            },
            new PopupItem
            {
                Label = loc["library.track_ban"],
                Value = () => state.Track?.Banned == true ? "⊘" : "○",
                KeepOpen = true,
                Change = _ => ToggleBanCurrent(),
                Activate = ToggleBanCurrent,
            },
            new PopupItem { Label = loc["library.album_favorite"], Activate = ToggleFavoriteAlbumPlaying },
            new PopupItem { Label = loc["eq.title"], Value = () => (config.EqEnabled ? loc["value.on"] : loc["value.off"]) + "  ›", IsGroup = true, Activate = () => Dispatcher.BeginInvoke(new Action(OpenEqualizerMenu)) },
        };
        if (VideoBehindItem() is PopupItem behind) items.Insert(0, behind);   // (a music video playing behind: back to it)

        PluginContext context = new()
        {
            Place = "nowplaying", Title = track.Title, Artist = track.Artist, AlbumArtist = track.AlbumArtist,
            Album = track.Album, Year = track.Year, Genre = track.Genre, Path = track.Url, Seconds = state.DurationMs / 1000,
        };
        // the music video (built in: also without the YouTube plugin)
        if (((Screens.IScreenHost)this).MusicVideoItem(context) is PopupItem watch) items.Add(watch);
        items.AddRange(PluginItems(context));
        if (AlbumLookup(track) is AlbumInfo album) items.AddRange(PluginItems(PluginContext.FromAlbum(album)));
        string artist = TrackArtistName(track);
        if (!string.IsNullOrWhiteSpace(artist)) items.AddRange(PluginItems(PluginContext.FromArtist(artist)));
        items.AddRange(LinkedVideoItems(track));   // the linked music video / live show / DVD: last

        menuPopup.Show(track.Title, items);
    }

    private AlbumInfo? AlbumLookup(TrackInfo track) => library.AlbumOf(track.Url);

    // ================================================================ gerenciador

    private static string KindTitleKey(AddonKind kind) => kind switch
    {
        AddonKind.Theme => "settings.addons_themes",
        AddonKind.Sound => "settings.addons_sounds",
        AddonKind.Icons => "settings.addons_icons",
        _ => "settings.addons_plugins",
    };

    /// <summary>The add-on is a streaming plugin (YouTube Music, Spotify...).</summary>
    private static bool IsStreamingEntry(AddonEntry e) =>
        e.Kind == AddonKind.Plugin && (e.UserFolder ?? e.BundledFolder) is string folder && PluginService.ReadManifest(folder)?.Stream != null;

    /// <summary>A section of the Add-ons page: a title, then one row per add-on (its status on the right; a click opens its page).</summary>
    private void AddAddonSection(string titleKey, AddonKind kind, bool? streaming = null)
    {
        List<AddonEntry> all = AddonManager.List(kind);
        List<AddonEntry> list = all.Where(e => !e.Hidden && (streaming == null || IsStreamingEntry(e) == streaming)).ToList();
        int hidden = streaming == true ? 0 : all.Count(e => e.Hidden);
        if (list.Count == 0 && hidden == 0) return;
        AddHeader(titleKey);
        for (int i = 0; i < list.Count; i++)
        {
            AddonEntry entry = list[i];
            int index = i;
            AddRow(entry.Name, () => AddonTags(entry), null, () => OpenAddonMenu(entry, index));
        }
        if (hidden > 0)
            AddRow(loc.Format("addons.restore_hidden", hidden), () => "›", null, () => OpenHiddenList(kind));
    }

    private int AddonCount(AddonKind kind) => AddonManager.List(kind).Count(e => !e.Hidden);

    private bool IsInUse(AddonEntry e) => e.Kind switch
    {
        AddonKind.Theme => theme.Id.Equals(e.Id, StringComparison.OrdinalIgnoreCase),
        AddonKind.Sound => string.Equals(sound.Pack, e.Id, StringComparison.OrdinalIgnoreCase),
        AddonKind.Icons => string.Equals(string.IsNullOrEmpty(config.IconPack) ? T.IconPack : config.IconPack, e.Id, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private string AddonTags(AddonEntry e)
    {
        List<string> tags = new();
        if (e.Kind == AddonKind.Plugin)
            tags.Add(loc[PluginService.All.FirstOrDefault(p => p.Manifest.Id.Equals(e.Id, StringComparison.OrdinalIgnoreCase)) is { Enabled: false } ? "addons.tag_off" : "addons.tag_on"]);
        else if (IsInUse(e))
            tags.Add("✓ " + loc["addons.tag_active"]);
        if (e.IsBundled && !e.IsUser) tags.Add(loc["addons.tag_builtin"]);
        return string.Join("  ·  ", tags);
    }

    private void OpenAddonList(AddonKind kind, int selected = 0)
    {
        List<AddonEntry> all = AddonManager.List(kind);
        List<AddonEntry> visible = all.Where(e => !e.Hidden).ToList();
        List<PopupItem> items = new();

        if (visible.Count == 0 && kind == AddonKind.Plugin)
            items.Add(new PopupItem { Label = loc["addons.no_plugins"] });

        for (int i = 0; i < visible.Count; i++)
        {
            AddonEntry entry = visible[i];
            int index = i;
            items.Add(new PopupItem { Label = entry.Name, Value = () => AddonTags(entry), Activate = () => OpenAddonMenu(entry, index) });
        }

        int hiddenCount = all.Count(e => e.Hidden);
        if (hiddenCount > 0)
            items.Add(new PopupItem { Label = loc.Format("addons.restore_hidden", hiddenCount), Value = () => "›", IsGroup = true, Activate = () => OpenHiddenList(kind) });
        items.Add(new PopupItem { Label = loc["settings.addons_install_file"], Activate = InstallFromFile });

        menuPopup.Show(loc[KindTitleKey(kind)], items, Math.Min(selected, items.Count - 1));
    }

    private void OpenHiddenList(AddonKind kind)
    {
        List<AddonEntry> hidden = AddonManager.List(kind).Where(e => e.Hidden).ToList();
        List<PopupItem> items = new();
        foreach (AddonEntry entry in hidden)
        {
            AddonEntry e = entry;
            items.Add(new PopupItem
            {
                Label = e.Name,
                Value = () => loc["addons.restore"],
                Activate = () =>
                {
                    AddonManager.SetHidden(e.Kind, e.Id, false);
                    AfterAddonsChanged();
                    ShowToast(loc.Format("addons.restored", e.Name));
                    OpenAddonList(kind);
                },
            });
        }
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => OpenAddonList(kind) });
        menuPopup.Show(loc[KindTitleKey(kind)], items);
    }

    private void OpenAddonMenu(AddonEntry entry, int listIndex)
    {
        List<PopupItem> items = new();

        switch (entry.Kind)
        {
            case AddonKind.Theme:
                items.Add(new PopupItem { Label = loc["addons.use_theme"], Activate = () => UseTheme(entry) });
                break;
            case AddonKind.Sound:
                items.Add(new PopupItem { Label = loc["addons.use_sound"], Activate = () =>
                {
                    config.SoundPack = entry.Id;
                    ApplySoundConfig();
                    sound.Play(UiSound.Select);
                    OpenAddonList(entry.Kind, listIndex);
                } });
                break;
            case AddonKind.Icons:
                items.Add(new PopupItem { Label = loc["addons.use_icons"], Activate = () =>
                {
                    config.IconPack = entry.Id;
                    ApplyTheme();
                    RefreshAll();
                    OpenAddonList(entry.Kind, listIndex);
                } });
                break;
            case AddonKind.Plugin:
            {
                PluginInfo? plugin = PluginService.All.FirstOrDefault(p => p.Manifest.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase))
                                     ?? PluginService.All.FirstOrDefault(p => Path.GetFileName(p.Folder).Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
                if (plugin != null)
                {
                    PluginInfo p = plugin;
                    items.Add(new PopupItem
                    {
                        Label = loc["addons.enabled"],
                        Value = () => OnOff(p.Enabled),
                        KeepOpen = true,
                        Change = _ => AddonManager.SetPluginEnabled(p.Manifest.Id, !p.Enabled),
                        Activate = () => AddonManager.SetPluginEnabled(p.Manifest.Id, !p.Enabled),
                    });
                    if (p.WantsRun)
                    {
                        items.Add(new PopupItem
                        {
                            Label = loc["addons.allow_run"],
                            Value = () => OnOff(p.CanRun),
                            KeepOpen = true,
                            Change = _ => AddonManager.SetRunAllowed(p.Manifest.Id, !p.CanRun),
                            Activate = () => AddonManager.SetRunAllowed(p.Manifest.Id, !p.CanRun),
                        });
                    }
                    if (p.IsSource && p.Enabled)
                        items.Add(new PopupItem { Label = loc.Format("source.open", p.Manifest.Name), Activate = () => OpenSource(p, "") });
                    if (p.IsServer && p.Enabled)
                        items.Add(new PopupItem { Label = loc.Format("source.open", p.Manifest.Name), Activate = () => OpenServer(p) });
                    if (p.Manifest.Stream != null && DesktopVisible)
                        items.Add(new PopupItem { Label = loc["addons.sign_out"], Activate = () => { desktopWindow?.StreamSignOut(p.Manifest.Id); ShowToast(loc.Format("addons.signed_out", p.Manifest.Name)); } });
                    if (p.Manifest.Settings.Count > 0)
                        items.Add(new PopupItem { Label = loc["plugin.settings"], Value = () => "›", IsGroup = true, Activate = () => ShowSourceSettingsTv(p, () => OpenAddonMenu(entry, listIndex)) });
                    if (p.Manifest.Actions.Count > 0)
                        items.Add(new PopupItem { Label = loc["addons.menu_items"], Value = () => "›", IsGroup = true, Activate = () => ShowPluginActions(p, entry, listIndex) });
                    items.Add(new PopupItem { Label = loc["addons.details"], Value = () => "›", IsGroup = true, Activate = () => ShowPluginDetails(p, entry, listIndex) });
                }
                break;
            }
        }

        if (entry.IsUser)
            items.Add(new PopupItem { Label = loc[entry.IsBundled ? "addons.delete_restore" : "addons.delete"], Activate = () => ConfirmRemove(entry, listIndex) });
        else
            items.Add(new PopupItem { Label = loc["addons.hide"], Activate = () => ConfirmRemove(entry, listIndex) });

        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => OpenAddonList(entry.Kind, listIndex) });
        menuPopup.Show(entry.Name, items);
    }

    private void OpenNewPlugin(PluginInfo plugin)
    {
        if (plugin.IsServer) OpenServer(plugin);
        else OpenSource(plugin, "");
    }

    private void UseTheme(AddonEntry entry)
    {
        theme = themes.Get(entry.Id);
        config.Theme = theme.Id;
        ApplyTheme();
        RefreshAll();
        OpenAddonList(AddonKind.Theme);
    }

    /// <summary>Liga e desliga cada item que o plugin coloca nos menus.</summary>
    private void ShowPluginActions(PluginInfo plugin, AddonEntry entry, int listIndex)
    {
        List<PopupItem> items = new();
        foreach (PluginAction action in plugin.Manifest.Actions)
        {
            PluginAction a = action;
            string id = plugin.Manifest.Id;
            items.Add(new PopupItem
            {
                Label = PluginService.TitleOf(a, loc.Language),
                Value = () => OnOff(AddonManager.IsActionEnabled(id, a.Id)),
                KeepOpen = true,
                Change = _ => { AddonManager.SetActionEnabled(id, a.Id, !AddonManager.IsActionEnabled(id, a.Id)); },
                Activate = () => { AddonManager.SetActionEnabled(id, a.Id, !AddonManager.IsActionEnabled(id, a.Id)); },
            });
        }
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { ApplyTheme(); RefreshAll(); OpenAddonMenu(entry, listIndex); } });
        menuPopup.Show(plugin.Manifest.Name, items);
    }

    private void ShowPluginDetails(PluginInfo plugin, AddonEntry entry, int listIndex)
    {
        PluginManifest m = plugin.Manifest;
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["addons.version"], Value = () => m.Version },
            new PopupItem { Label = loc["addons.author"], Value = () => string.IsNullOrWhiteSpace(m.Author) ? "—" : m.Author },
        };
        if (!string.IsNullOrWhiteSpace(m.Description))
            items.Add(new PopupItem { Label = m.Description });
        foreach (PluginAction action in m.Actions)
        {
            PluginAction a = action;
            items.Add(new PopupItem { Label = "• " + PluginService.TitleOf(a, loc.Language), Value = () => string.Join(", ", a.Places) });
        }
        if (plugin.WantsRun)
            items.Add(new PopupItem { Label = loc["addons.permissions"], Value = () => loc["addons.allow_run"] });
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => OpenAddonMenu(entry, listIndex) });
        menuPopup.Show(m.Name, items, items.Count - 1);
    }

    private void ConfirmRemove(AddonEntry entry, int listIndex)
    {
        bool delete = entry.IsUser;
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc[delete ? "addons.yes_delete" : "addons.yes_hide"], Activate = () => DoRemove(entry) },
            new PopupItem { Label = loc["addons.cancel"], IsBack = true, Activate = () => OpenAddonMenu(entry, listIndex) },
        };
        menuPopup.Show(loc.Format(delete ? "addons.confirm_delete" : "addons.confirm_hide", entry.Name), items, 1);
    }

    private void DoRemove(AddonEntry entry)
    {
        // regras para não deixar o programa sem o essencial
        if (entry.Kind == AddonKind.Theme && AddonManager.List(AddonKind.Theme).Count(e => !e.Hidden) <= 1)
        {
            ShowToast(loc["addons.last_theme"]);
            OpenAddonList(entry.Kind);
            return;
        }
        if (entry.Kind == AddonKind.Icons && entry.Id.Equals("material", StringComparison.OrdinalIgnoreCase) && !entry.IsUser)
        {
            ShowToast(loc["addons.protected"]);
            OpenAddonList(entry.Kind);
            return;
        }

        // (a plugin's program running from its folder: ended first, its settings forgotten with it)
        if (entry.Kind == AddonKind.Plugin)
        {
            PluginInfo? plugin = PluginService.All.FirstOrDefault(p => p.Manifest.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p.Folder).Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
            if (plugin != null)
            {
                ForgetSource(plugin.Manifest.Id);
                if (servers.Remove(plugin.Manifest.Id, out MediaServerLink? server)) server.Dispose();
                if (entry.IsUser && !entry.IsBundled) PluginSettings.Forget(plugin.Manifest.Id);
            }
        }
        string? outcome = AddonManager.Remove(entry);
        if (outcome == null)
        {
            ShowToast(loc.Format("addons.delete_failed", entry.Name));
            OpenAddonList(entry.Kind);
            return;
        }

        // o que estava em uso e sumiu é trocado
        switch (entry.Kind)
        {
            case AddonKind.Theme:
                if (!themes.Discover().Any(t => t.Id.Equals(theme.Id, StringComparison.OrdinalIgnoreCase)) || IsInUse(entry) && outcome == "hidden")
                {
                    theme = themes.Discover().FirstOrDefault() ?? theme;
                    config.Theme = theme.Id;
                    ApplyTheme();
                    RefreshAll();
                }
                break;
            case AddonKind.Sound:
                if (string.Equals(config.SoundPack, entry.Id, StringComparison.OrdinalIgnoreCase)) config.SoundPack = null;
                break;
            case AddonKind.Icons:
                if (string.Equals(config.IconPack, entry.Id, StringComparison.OrdinalIgnoreCase)) config.IconPack = "";
                break;
        }
        AfterAddonsChanged();
        ShowToast(loc.Format(outcome == "deleted" ? "addons.deleted" : "addons.hidden", entry.Name));
        OpenAddonList(entry.Kind);
    }

    /// <summary>Recarrega o que depende dos add-ons (plugins, tema atual, sons) depois de instalar, apagar ou esconder.</summary>
    private void AfterAddonsChanged()
    {
        PluginService.Reload();
        theme = themes.Get(config.Theme);
        ApplyTheme();
        sound.LoadPack(config.SoundPack ?? T.Ui.SoundPack);
        ApplySoundConfig();
        RefreshAll();
        desktopWindow?.RestyleFromOutside();   // (the desktop's top bar: a button for each streaming plugin that is on)
        // (the Add-ons page lists what is installed: built again, on the same row)
        if (categories.Count > 0)
        {
            bool inside = inOptions;
            RebuildSettingsKeepingPlace();
            inOptions = inside;
            RefreshSettings();
        }
    }

    // ================================================================ instalar

    private void InstallFromFile()
    {
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = loc["addons.pick_zip"],
            Filter = "Add-on (*.lyraplugin, *.zip)|*.lyraplugin;*.lyraaddon;*.zip|*.*|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true) InstallAddons(dialog.FileNames);
    }

    private void InstallFromFolder()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = loc["addons.pick_folder"] };
        if (dialog.ShowDialog(this) == true) InstallAddons(new[] { dialog.FolderName });
    }

    /// <summary>Asks first (an add-on runs code of its own): which ones, then Install or Cancel.</summary>
    private void InstallAddons(IEnumerable<string> paths)
    {
        List<string> list = paths.ToList();
        if (list.Count == 0) return;
        string names = string.Join(", ", list.Select(p => Path.GetFileNameWithoutExtension(p.TrimEnd(Path.DirectorySeparatorChar))));
        List<PopupItem> ask = new()
        {
            new PopupItem { Label = loc.Format("addons.confirm_what", names) },
            new PopupItem { Label = loc["addons.confirm_go"], Activate = () => InstallAddonsNow(list) },
            new PopupItem { Label = loc["tags.cancel"], Activate = () => { } },
        };
        menuPopup.Show(loc["addons.confirm_title"], ask, 1);
    }

    private void InstallAddonsNow(IEnumerable<string> paths)
    {
        List<PopupItem> items = new();
        bool changed = false;
        StopSources();   // (a plugin being updated may be running from the folder that's replaced)
        StopServers();
        HashSet<string> installedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            InstallResult result = AddonManager.Install(path);
            changed |= result.Any;
            installedNames.UnionWith(result.Installed);
            installedNames.UnionWith(result.Updated);
            foreach (string name in result.Installed) items.Add(new PopupItem { Label = "✓ " + loc["addons.installed"], Value = () => name });
            foreach (string name in result.Updated) items.Add(new PopupItem { Label = "↻ " + loc["addons.updated"], Value = () => name });
            foreach (string warning in result.Warnings) items.Add(new PopupItem { Label = "! " + loc.Format("addons.warn_skipped", warning) });
            if (result.Error != null)
                items.Add(new PopupItem { Label = "! " + Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), Value = () => loc["addons.err_" + result.Error] });
        }

        if (changed) AfterAddonsChanged();

        // plugins que pedem para executar programas: avisa onde liberar
        foreach (PluginInfo plugin in PluginService.All.Where(p => p.WantsRun && !p.CanRun && !p.Bundled))
            items.Add(new PopupItem { Label = loc.Format("addons.run_warning", plugin.Manifest.Name) });

        StartServers();   // (the servers that were running, again; a new one once it's allowed)
        // a music source or a server just installed (Soulseek, the media server...): its window opens, to allow it and
        // fill in its settings
        PluginInfo? newSource = PluginService.All.FirstOrDefault(p => (p.IsSource || p.IsServer) && p.Enabled && installedNames.Contains(p.Manifest.Name));
        if (DesktopVisible)
        {
            // (the desktop mode: a short message, not TV mode's menu)
            ShowToast(string.Join("  ·  ", items.Select(i => i.Value == null ? i.Label : i.Label + " " + i.Value())));
            if (newSource != null) OpenNewPlugin(newSource);
            return;
        }
        if (newSource != null)
        {
            ShowToast(loc.Format("addons.installed_named", newSource.Manifest.Name));
            OpenNewPlugin(newSource);
            return;
        }
        items.Add(new PopupItem { Label = loc["addons.ok"], Activate = () => { } });
        menuPopup.Show(loc["addons.install_title"], items, items.Count - 1);
    }

    private static void OpenAddonsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            Process.Start(new ProcessStartInfo(AppConfig.DataDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLog.Write("abrir pasta de add-ons", ex);
        }
    }

    PopupItem? Screens.IScreenHost.MusicVideoItem(PluginContext song)
    {
        if (AppMode.Movies || !YoutubeReady()) return null;
        if (PluginService.ActionsFor(song).Any(x => x.Action.Type.Equals("video", StringComparison.OrdinalIgnoreCase) && x.Plugin.Enabled)) return null;
        return new PopupItem { Label = loc["video.watch"], Activate = () => _ = StartYoutubeAsync(song) };
    }
}
