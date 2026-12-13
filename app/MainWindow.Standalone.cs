using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The standalone player (the app's own engine and library) and the MusicBee mode: switching between them, the first-run
// offer, the music folders, and bringing MusicBee's library in.
public partial class MainWindow
{
    private bool IsStandalone => !string.Equals(config.PlayerMode, "musicbee", StringComparison.OrdinalIgnoreCase);

    /// <summary>Messages only the app's own engine sends. True when handled.</summary>
    private bool OnLocalMessage(string? type, JsonElement m)
    {
        if (OnToolsMessage(type, m)) return true;   // the tag tools (MainWindow.Tagging.cs)
        if (type != null && ((IScreenHost)this).Lyrics.OnMessage(type, m)) return true;   // "Search lyrics" (Core/LyricSearch.cs)
        switch (type)
        {
            case "local_notice":
                {
                    object[] args = m.Arr("args").Select(a => (object)(a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : a.ToString())).ToArray();
                    ShowToast(loc.Format(m.Str("key") ?? "", args));
                    return true;
                }
            case "sync_done":
                OnSyncDone(m);
                return true;
            case "library_info":
                return true;
            case "backup_done":
                OnBackupDone(m);
                return true;
        }
        return false;
    }

    private void OnSyncDone(JsonElement m)
    {
        bool silent = m.Bool("silent");
        string? error = m.Str("error");
        string player = m.Str("player") ?? "musicbee";
        if (player != "musicbee")
        {
            OnImportDone(player, m, error);
            return;
        }
        if (m.Bool("ok"))
        {
            if (!config.MusicBeeImported)
            {
                config.MusicBeeImported = true;
                config.Save();
            }
            int added = (int)m.Num("added"), updated = (int)m.Num("updated"), lists = (int)m.Num("playlists");
            if (!silent) ShowToast(loc.Format("local.sync_done", added, updated, lists, (int)m.Num("total")));
            else if (added + updated + lists > 0) ShowToast(loc.Format("local.sync_done_startup", added, updated, lists));
            if (page == ScreenId.Settings) RefreshSettings();
            return;
        }
        if (silent || error == "cancelled") return;
        ShowToast(loc["local.sync_err_" + (error ?? "error")]);
        // no export file: offer the other way (MusicBee opened hidden), or the MusicBee mode
        if (error is "xml_missing" or "plugin_unreachable") ShowSyncAlternatives(error);
    }

    // ================================================================ other players (iTunes, MediaMonkey, Clementine, Strawberry, Kodi, playlist files)

    /// <summary>Another player's import ended: what came in, or why not (no library found: choose its file or folder).</summary>
    private void OnImportDone(string player, JsonElement m, string? error)
    {
        string name = loc["import.player_" + player];
        if (m.Bool("ok"))
        {
            config.ImportedPlayers[player] = DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
            config.Save();
            ShowToast(loc.Format("import.done", name, (int)m.Num("added"), (int)m.Num("updated"), (int)m.Num("playlists")));
            if (page == ScreenId.Settings) RefreshSettings();
            return;
        }
        if (error == "cancelled") return;
        ShowToast(loc.Format("import.err_" + (error is "import_missing" or "import_unreadable" or "xml_invalid" or "import_key" or "import_denied" ? error : "error"), name));
        if (PlayerImport.IsServer(player)) { if (error is "import_missing" or "import_key" or "import_denied") ServerImportMenu(player); }
        else if (error is "import_missing" or "import_unreadable" or "xml_invalid") PickImportSource(player);
    }

    /// <summary>The players' rows: each imports at once from where it usually keeps its library, else asks where it is.</summary>
    private void AddImportRows()
    {
        foreach (string player in PlayerImport.Players)
        {
            string p = player;
            AddRow("import.player_" + p, () => config.ImportedPlayers.TryGetValue(p, out string? when) ? loc.Format("import.last", when) : "…", null, () => ImportMenu(p));
        }
    }

    private void ImportMenu(string player)
    {
        if (!client.IsLocal) { ShowToast(loc["local.only_standalone"]); return; }
        if (PlayerImport.IsServer(player)) { ServerImportMenu(player); return; }
        string? found = player == "playlists" ? null : PlayerImport.DefaultPath(player);
        List<PopupItem> items = new();
        if (found != null)
            items.Add(new PopupItem { Label = loc["import.now"], Value = () => System.IO.Path.GetFileName(found), Activate = () => client.Send(new { cmd = "import_player", player, path = found }) });
        items.Add(new PopupItem { Label = loc[player == "playlists" ? "import.pick_folder" : "import.pick_file"], Activate = () => PickImportSource(player) });
        items.Add(new PopupItem { Label = loc["import.what"], Activate = () => ShowToast(loc["import.what_" + (player == "playlists" ? "playlists" : "library")]) , KeepOpen = true });
        menuPopup.Show(loc["import.player_" + player], items);
        RefreshHints();
    }

    /// <summary>A server (Jellyfin / Emby, Plex): its address, its key (and Jellyfin's user), then the import.</summary>
    private void ServerImportMenu(string player, int selected = 0)
    {
        bool plex = player == "plex";
        string Masked(string? key) => string.IsNullOrWhiteSpace(key) ? loc["value.none"] : "••••" + key.Trim()[^Math.Min(4, key.Trim().Length)..];
        void Ask(string title, string current, Action<string> set, int back) =>
            ((IScreenHost)this).ShowTextEntry(loc[title], current, text =>
            {
                set(text.Trim());
                config.Save();
                ServerImportMenu(player, back);
            }, null, () => ServerImportMenu(player, back));
        List<PopupItem> items = new()
        {
            new()
            {
                Label = loc["import.server_address"],
                Value = () => (plex ? config.PlexUrl : config.JellyfinUrl) is { Length: > 0 } url ? url : loc["value.none"],
                Activate = () => Ask("import.server_address", (plex ? config.PlexUrl : config.JellyfinUrl) ?? (plex ? "http://localhost:32400" : "http://localhost:8096"),
                    v => { if (plex) config.PlexUrl = v; else config.JellyfinUrl = v; }, 0),
            },
            new()
            {
                Label = loc[plex ? "import.plex_token" : "import.jellyfin_key"],
                Value = () => Masked(plex ? config.PlexToken : config.JellyfinKey),
                Activate = () => Ask(plex ? "import.plex_token" : "import.jellyfin_key", (plex ? config.PlexToken : config.JellyfinKey) ?? "",
                    v => { if (plex) config.PlexToken = v; else config.JellyfinKey = v; }, 1),
            },
        };
        if (!plex)
            items.Add(new()
            {
                Label = loc["import.jellyfin_user"],
                Value = () => string.IsNullOrWhiteSpace(config.JellyfinUser) ? loc["import.jellyfin_user_auto"] : config.JellyfinUser!,
                Activate = () => Ask("import.jellyfin_user", config.JellyfinUser ?? "", v => config.JellyfinUser = v.Length == 0 ? null : v, 2),
            });
        items.Add(new() { Label = loc["import.now"], Activate = () => client.Send(new { cmd = "import_player", player, path = "" }) });
        items.Add(new() { Label = loc["import.what"], KeepOpen = true, Activate = () => ShowToast(loc["import.what_" + player]) });
        menuPopup.Show(loc["import.player_" + player], items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    /// <summary>Where the player's library is: its file (XML, database), or the folder of playlist files.</summary>
    private void PickImportSource(string player)
    {
        if (player == "playlists")
        {
            PickFolder(loc["import.pick_folder"], folder => client.Send(new { cmd = "import_player", player, path = folder }));
            return;
        }
        if (videoHost == null) { ShowToast(loc["local.no_browser"]); return; }
        string[] types = player == "itunes" ? new[] { ".xml" } : new[] { ".db", ".DB" };
        videoHost.Browse(loc["import.pick_file"], true, path =>
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            client.Send(new { cmd = "import_player", player, path });
        }, types);
    }

    private void ShowSyncAlternatives(string reason)
    {
        List<PopupItem> items = new();
        if (reason == "xml_missing" && MusicBeeLauncher.FindExecutable(config.MusicBeePath) != null)
            items.Add(new PopupItem { Label = loc["local.import_launch"], Activate = () => StartMusicBeeSync("launch") });
        items.Add(new PopupItem { Label = loc["local.pick_xml"], Activate = PickMusicBeeXml });
        items.Add(new PopupItem { Label = loc["local.use_musicbee_mode"], Activate = () => SwitchPlayerMode("musicbee") });
        items.Add(new PopupItem { Label = loc["local.later"], Activate = () => { } });
        menuPopup.Show(loc["local.sync_err_" + reason], items);
        RefreshHints();
    }

    private void StartMusicBeeSync(string method)
    {
        if (!client.IsLocal)
        {
            ShowToast(loc["local.only_standalone"]);
            return;
        }
        client.Send(new { cmd = "sync_musicbee", method });
    }

    // ================================================================ first run

    /// <summary>Once, in the standalone mode: where the music comes from (MusicBee's library, folders, or the MusicBee mode).</summary>
    private void ScheduleStandaloneSetup()
    {
        if (AppMode.Movies || !IsStandalone || config.StandaloneSetupDone) return;
        DispatcherTimer wait = new() { Interval = TimeSpan.FromMilliseconds(600) };
        int tries = 0;
        wait.Tick += (_, _) =>
        {
            tries++;
            if (splashActive && tries < 20) return;
            if ((menuPopup.IsOpen || textEntry.IsOpen) && tries < 60) return;
            wait.Stop();
            OfferStandaloneSetup();
        };
        wait.Start();
    }

    private void OfferStandaloneSetup()
    {
        void Done()
        {
            config.StandaloneSetupDone = true;
            config.Save();
        }

        bool musicBeeHere = MusicBeeLauncher.IsRunning()
                            || MusicBeeLauncher.FindExecutable(config.MusicBeePath) != null
                            || MusicBeeSync.FindXml(config) != null;
        List<PopupItem> items = new();
        if (musicBeeHere)
        {
            items.Add(new PopupItem
            {
                Label = loc["local.setup_import"],
                Value = () => loc["local.setup_import_sub"],
                Activate = () => { Done(); StartMusicBeeSync("export"); },
            });
        }
        items.Add(new PopupItem { Label = loc["local.setup_folders"], Activate = () => { Done(); AddMusicFolder(); } });
        if (musicBeeHere)
            items.Add(new PopupItem { Label = loc["local.use_musicbee_mode"], Activate = () => { Done(); SwitchPlayerMode("musicbee"); } });
        items.Add(new PopupItem { Label = loc["local.later"], Activate = Done });
        menuPopup.Show(loc["local.setup_title"], items);
        RefreshHints();
    }

    // ================================================================ modes

    private void SwitchPlayerMode(string mode)
    {
        if (AppMode.Movies) return;
        mode = mode == "musicbee" ? "musicbee" : "standalone";
        if (string.Equals(config.PlayerMode, mode, StringComparison.OrdinalIgnoreCase)) return;
        CrashLog.Mark("modo do player: " + mode);
        config.PlayerMode = mode;
        config.Save();
        client.Restart();
        library.Invalidate();
        if (page == ScreenId.Library) library.EnsureLoaded(client);
        ShowToast(loc[mode == "musicbee" ? "local.mode_now_musicbee" : "local.mode_now_standalone"]);
        if (mode == "musicbee") _ = StartupAsync();
        else ScheduleStandaloneSetup();
        if (page == ScreenId.Settings) RebuildSettingsKeepingPlace();
    }

    // ================================================================ music folders

    private void MusicFoldersMenu(int selected = 0)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = "＋  " + loc["local.add_folder"], Activate = AddMusicFolder },
        };
        foreach (string folder in config.MusicFolders.ToList())
        {
            string f = folder;
            items.Add(new PopupItem
            {
                Label = f,
                Value = () => !Directory.Exists(f) ? loc["local.folder_missing"] : loc["category." + FolderCategory(f)],
                Activate = () => FolderOptions(f),
            });
        }
        menuPopup.Show(loc["local.folders_title"], items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    private string FolderCategory(string folder) =>
        config.FolderCategories.FirstOrDefault(kv => string.Equals(kv.Key.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).Value is string c
        && c is "classical" or "soundtracks" ? c : "modern";

    private void FolderOptions(string folder)
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                // the library's category of everything in this folder (a song's CATEGORY tag still wins)
                Label = loc["tools.folder_category"],
                Value = () => loc["category." + FolderCategory(folder)],
                KeepOpen = true,
                Change = d => SetFolderCategory(folder, d),
                Activate = () => SetFolderCategory(folder, 1),
            },
            new PopupItem
            {
                Label = loc["local.remove_folder"],
                Value = () => loc["local.remove_folder_sub"],
                Activate = () =>
                {
                    config.MusicFolders.RemoveAll(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase));
                    config.Save();
                    ShowToast(loc["local.folder_removed"]);
                    MusicFoldersMenu();
                },
            },
            new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => MusicFoldersMenu() },
        };
        menuPopup.Show(folder, items);
        RefreshHints();
    }

    private void SetFolderCategory(string folder, int d)
    {
        string[] order = { "modern", "classical", "soundtracks" };
        string next = order[((Array.IndexOf(order, FolderCategory(folder)) + d) % 3 + 3) % 3];
        foreach (string key in config.FolderCategories.Keys.Where(k => string.Equals(k.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList())
            config.FolderCategories.Remove(key);
        if (next != "modern") config.FolderCategories[folder] = next;
        CrashLog.Mark("categoria da pasta " + folder + ": " + next);
        config.Save();
        OnEventMessage("library_changed");   // the songs come again with their category
    }

    /// <summary>The app's own folder browser (the one the videos use); the folder joins the list and is scanned.</summary>
    private void AddMusicFolder()
    {
        if (videoHost == null)
        {
            ShowToast(loc["local.no_browser"]);
            return;
        }
        videoHost.Browse(loc["local.add_folder"], false, path =>
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string folder = path.TrimEnd('\\');
            if (folder.Length == 2 && folder[1] == ':') folder += "\\";
            if (!config.MusicFolders.Any(x => string.Equals(x.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            {
                config.MusicFolders.Add(folder);
                config.Save();
            }
            if (client.IsLocal) client.Send(new { cmd = "scan_library" });
            else ShowToast(loc["local.folder_added_later"]);
        });
    }

    private void PickMusicBeeXml()
    {
        if (videoHost == null) return;
        videoHost.Browse(loc["local.pick_xml"], true, path =>
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            config.MusicBeeXmlPath = path;
            config.Save();
            if (page == ScreenId.Settings) RefreshSettings();
            StartMusicBeeSync("xml");
        }, new[] { ".xml" });
    }

    private void XmlOptions()
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["local.pick_xml"], Activate = PickMusicBeeXml },
            new PopupItem
            {
                Label = loc["local.xml_auto"],
                Activate = () =>
                {
                    config.MusicBeeXmlPath = "";
                    config.Save();
                    RefreshSettings();
                },
            },
        };
        menuPopup.Show(loc["settings.mb_xml"], items);
        RefreshHints();
    }

    /// <summary>What is playing, shared with Windows' media controls, and the control API for other apps.</summary>
    private void AddSharingRows()
    {
        AddRow("settings.share_now_playing", () => OnOff(config.ShareNowPlaying), _ => SetShareNowPlaying(!config.ShareNowPlaying));
        AddRow("settings.remote_api", () => config.RemoteApi ? (controlServer != null ? "127.0.0.1:" + controlServer.Port : loc["remote.not_running"]) : loc["value.off"],
            _ => SetRemoteApi(!config.RemoteApi));
        AddRow("settings.remote_api_port", () => config.RemoteApiPort.ToString(), null, () =>
            textEntry.Show(loc["settings.remote_api_port"], config.RemoteApiPort.ToString(), text =>
            {
                if (!int.TryParse(text.Trim(), out int port) || port < 1024 || port > 65535) { ShowToast(loc["remote.bad_port"]); return; }
                config.RemoteApiPort = port;
                if (config.RemoteApi) SetRemoteApi(true);
                RefreshSettings();
            }));
        if (AppMode.Movies) return;

        // the phone remote (Android app) on the home network: MainWindow.PhoneRemote.cs
        AddHeader("settings.phone_header");
        AddRow("settings.phone_remote", PhoneRemoteValue, _ => SetPhoneRemote(!config.PhoneRemote));
        AddRow("settings.phone_get_app", RemoteApkValue, null, () => ShowToast(RemoteApkValue()));
        // the server plugins (the media server): their state, and their menu
        foreach (PluginInfo server in ServerPlugins)
        {
            PluginInfo p = server;
            AddRow(p.Manifest.Name, () => servers.TryGetValue(p.Manifest.Id, out MediaServerLink? link) ? ServerStateText(link) : loc["server.state_off"], null, () => OpenServer(p));
        }
        AddRow("settings.phone_pair", () => "…", null, StartPairing);
        AddRow("settings.phone_paired", () => config.PairedPhones.Count == 0 ? loc["value.none"] : config.PairedPhones.Count.ToString(), null, PairedPhonesMenu);
        AddRow("settings.phone_port", () => config.PhoneRemotePort.ToString(), null, () =>
            textEntry.Show(loc["settings.phone_port"], config.PhoneRemotePort.ToString(), text =>
            {
                if (!int.TryParse(text.Trim(), out int port) || port < 1024 || port > 65535 || port == PhoneDiscoveryPort) { ShowToast(loc["remote.bad_port"]); return; }
                config.PhoneRemotePort = port;
                config.Save();
                if (config.PhoneRemote) SetPhoneRemote(true);
                RefreshSettings();
            }));
    }

    private string XmlValue()
    {
        if (!string.IsNullOrWhiteSpace(config.MusicBeeXmlPath)) return Path.GetFileName(Path.GetDirectoryName(config.MusicBeeXmlPath)) + "\\" + Path.GetFileName(config.MusicBeeXmlPath);
        string? found = MusicBeeSync.FindXml(config);
        return found == null ? loc["local.xml_none"] : loc["local.xml_found"];
    }

    // ================================================================ settings

    /// <summary>Settings › Player and library.</summary>
    private void BuildPlayerSettings()
    {
        if (AppMode.Movies)
        {
            // Media Center: only what is shared with Windows and other apps
            BeginCategory("settings.cat.sharing");
            AddSharingRows();
            return;
        }
        BeginCategory("settings.cat.player");
        bool hideMusicBee = IsStandalone && config.HideMusicBee;
        if (!hideMusicBee)
            AddRow("settings.player_mode", () => OnOff(!IsStandalone),
                _ => SwitchPlayerMode(IsStandalone ? "musicbee" : "standalone"));
        if (IsStandalone)
            AddRow("settings.hide_musicbee", () => OnOff(config.HideMusicBee), _ =>
            {
                config.HideMusicBee = !config.HideMusicBee;
                config.Save();
                RefreshSettings();
            });

        if (!IsStandalone)
        {
            AddRow("settings.player_mode_hint", () => "", null, () => SwitchPlayerMode("standalone"));
            AddBackupRows();
            BeginSub("settings.cat.sharing");
            AddSharingRows();
            return;
        }

        // submenus: the music folders, MusicBee's library, sharing
        BeginSub("settings.library_header");
        AddRow("settings.music_folders", () => config.MusicFolders.Count == 0 ? loc["value.none"] : config.MusicFolders.Count.ToString(), null, () => MusicFoldersMenu());
        AddRow("settings.scan_now", () => "…", null, () => client.Send(new { cmd = "scan_library" }));
        AddRow("settings.scan_on_start", () => OnOff(config.ScanOnStart), _ => config.ScanOnStart = !config.ScanOnStart);
        AddSoundRows();

        if (!hideMusicBee)
        {
        BeginSub("settings.mb_header");
        AddRow("settings.mb_import_now", () => config.MusicBeeImported ? loc["local.imported"] : "…", null,
            () => StartMusicBeeSync(config.MusicBeeSyncMethod == "launch" ? "launch" : "export"));
        AddRow("settings.mb_import_launch_once", () => "…", null, () => StartMusicBeeSync("launch"));
        AddRow("settings.mb_import_playlists", () => OnOff(config.MusicBeeImportPlaylists), _ => config.MusicBeeImportPlaylists = !config.MusicBeeImportPlaylists);
        AddRow("settings.mb_sync_on_start", () => OnOff(config.MusicBeeSyncOnStart), _ => config.MusicBeeSyncOnStart = !config.MusicBeeSyncOnStart);
        AddRow("settings.mb_sync_method", () => loc[config.MusicBeeSyncMethod == "launch" ? "value.sync_launch" : "value.sync_export"], _ =>
            config.MusicBeeSyncMethod = config.MusicBeeSyncMethod == "launch" ? "export" : "launch");
        AddRow("settings.mb_xml", XmlValue, null, XmlOptions);
        }
        BeginSub("settings.import_header");
        AddImportRows();
        AddBackupRows();
        BeginSub("settings.cat.sharing");
        AddSharingRows();
    }
}
