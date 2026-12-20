using System.IO;
using System.Windows;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

/// <summary>
/// Music source plugins (Soulseek...): their program started when they're used and stopped when they're not (10 minutes
/// after the last use, unless "stay online" is on, and never while something downloads or uploads); the library shared
/// when its setting is on; finished downloads moved to the new-music folder, where the review takes them. The desktop
/// mode shows them in its Find music window, TV mode in menus.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, MusicSource> sources = new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? sourceIdle, shareLater;

    private void InitSources()
    {
        MusicSource.AppVersion = BuildId;
        // (its menus closed — not just one menu after another: it may be stopped once unused)
        menuPopup.Closed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!menuPopup.IsOpen) tvSource = null;
        }), DispatcherPriority.Background);
        PluginService.SourceHandler = (plugin, query) =>
        {
            OpenSource(plugin, query);
            return true;
        };
        // (the downloads not finished when the app was closed go on, a little after it opens)
        DispatcherTimer resume = new() { Interval = TimeSpan.FromSeconds(6) };
        resume.Tick += (_, _) =>
        {
            resume.Stop();
            foreach (PluginInfo plugin in SourcePlugins)
            {
                if (!SourceAllowed(plugin) || !PluginSettings.Ready(plugin)) continue;
                MusicSource s = SourceFor(plugin);
                if (!s.HasPending) continue;
                s.ResumePending();
                CrashLog.Mark($"plugin {plugin.Manifest.Id}: going on with the downloads left from last time");
            }
        };
        resume.Start();
        // (the library changed: what's shared follows, a little later)
        library.Changed += () =>
        {
            if (!sources.Values.Any(s => s.Online)) return;
            shareLater ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            shareLater.Tick -= ShareAgain;
            shareLater.Tick += ShareAgain;
            shareLater.Stop();
            shareLater.Start();
        };
    }

    private void ShareAgain(object? sender, EventArgs e)
    {
        shareLater?.Stop();
        foreach (MusicSource s in sources.Values.Where(s => s.Online)) ShareLibraryWith(s);
    }

    /// <summary>The enabled music source plugins.</summary>
    public IReadOnlyList<PluginInfo> SourcePlugins => PluginService.All.Where(p => p.Enabled && p.IsSource).ToList();

    public MusicSource SourceFor(PluginInfo plugin)
    {
        if (sources.TryGetValue(plugin.Manifest.Id, out MusicSource? had) && ReferenceEquals(had.Plugin.Manifest, plugin.Manifest)) return had;
        had?.Dispose();
        MusicSource s = new(plugin, Dispatcher);
        s.Notice += text => ShowToast(plugin.Manifest.Name + ": " + text);
        s.Finished += d => SourceFinished(s, d);
        s.ShareWanted += () => ShareLibraryWith(s);
        sources[plugin.Manifest.Id] = s;
        if (sourceIdle == null)
        {
            sourceIdle = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            sourceIdle.Tick += (_, _) => StopIdleSources();
            sourceIdle.Start();
        }
        return s;
    }

    /// <summary>It may run its program (asked once; the plugins that come with the app may).</summary>
    public bool SourceAllowed(PluginInfo plugin) => plugin.Bundled || AddonManager.RunAllowed(plugin.Manifest.Id);

    public void AllowSource(PluginInfo plugin)
    {
        AddonManager.SetRunAllowed(plugin.Manifest.Id, true);
        CrashLog.Mark($"plugin {plugin.Manifest.Id}: allowed to run its program");
    }

    /// <summary>Starts it (signs in) when it may and its settings are filled in.</summary>
    public bool ConnectSource(MusicSource s)
    {
        if (!SourceAllowed(s.Plugin) || !PluginSettings.Ready(s.Plugin)) return false;
        s.Start(BuildId);
        return true;
    }

    /// <summary>A setting changed: kept, and a running program signs in again with it.</summary>
    public void SetSourceSetting(PluginInfo plugin, string id, string value)
    {
        PluginSettings.Set(plugin, id, value);
        if (plugin.IsServer)
        {
            ApplyServer(plugin);   // (the server starts again with it)
            return;
        }
        if (sources.TryGetValue(plugin.Manifest.Id, out MusicSource? s) && s.Running)
        {
            if (id.Equals("share", StringComparison.OrdinalIgnoreCase)) ShareLibraryWith(s);
            else s.Restart(BuildId);
        }
    }

    void IScreenHost.OpenFindMusic()
    {
        List<PluginInfo> found = SourcePlugins.ToList();
        if (found.Count == 0) { ShowToast(loc["source.none"]); return; }
        if (found.Count == 1) { OpenSource(found[0], ""); return; }
        menuPopup.Show(loc["menu.find_music"], found.Select(p => new PopupItem { Label = p.Manifest.Name, Activate = () => OpenSource(p, "") }).ToList());
    }

    /// <summary>Opens its window (desktop mode) or its menu (TV mode), searching for the text given.</summary>
    private void OpenSource(PluginInfo plugin, string query)
    {
        MusicSource s = SourceFor(plugin);
        s.Touch();
        if (DesktopVisible && desktopWindow != null)
        {
            desktopWindow.OpenFindMusic(s, query);
            return;
        }
        OpenSourceTv(s, query);
    }

    /// <summary>The library's songs (the files on this computer), shared when its setting is on — or nothing.</summary>
    private void ShareLibraryWith(MusicSource s)
    {
        if (!s.Plugin.CanShare || !PluginSettings.GetBool(s.Plugin, "share") || !library.Loaded)
        {
            s.Share(Array.Empty<string>());
            return;
        }
        List<string> files = library.AllTracks.Select(t => t.Url)
            .Where(u => u.Length > 3 && u[1] == ':' && (u[2] == '\\' || u[2] == '/'))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.Share(files);
        CrashLog.Mark($"plugin {s.Plugin.Manifest.Id}: sharing {files.Count} songs");
    }

    /// <summary>Stops the programs that haven't been used for 10 minutes (nothing moving, no window open, "stay online" off).</summary>
    private void StopIdleSources()
    {
        foreach (MusicSource s in sources.Values)
        {
            if (!s.Running || s.Busy) continue;
            if (desktopWindow?.FindMusic.Shows(s) == true || tvSource == s) continue;
            if (PluginSettings.GetBool(s.Plugin, "stay_online")) continue;
            if (DateTime.UtcNow - s.LastUsed < TimeSpan.FromMinutes(10)) continue;
            CrashLog.Mark($"plugin {s.Plugin.Manifest.Id}: unused for 10 minutes, stopped");
            s.Stop();
        }
    }

    private void StopSources()
    {
        foreach (MusicSource s in sources.Values) s.Dispose();
        sources.Clear();
    }

    /// <summary>The plugin was removed or turned off: its program ends.</summary>
    private void ForgetSource(string pluginId)
    {
        if (!sources.Remove(pluginId, out MusicSource? s)) return;
        s.Dispose();
    }

    /// <summary>
    /// An album came in: moved to the new-music folder (the review takes it from there), or, with none (or MusicBee
    /// playing), to Music\&lt;the plugin's name&gt;.
    /// </summary>
    private void SourceFinished(MusicSource s, SourceDownload d)
    {
        string inbox = config.InboxFolder;
        // the plugin's own "Downloads go to" folder first (when set), else the new-music folder, else Music\<the plugin>
        string chosen = PluginSettings.Get(s.Plugin, "download_folder").Trim();
        bool own = chosen.Length > 0 && Path.IsPathFullyQualified(chosen);
        bool toInbox = !own && IsStandalone && !string.IsNullOrWhiteSpace(inbox) && Directory.Exists(inbox);
        string targetRoot = own ? chosen : toInbox ? inbox : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), s.Plugin.Manifest.Name);
        if (toInbox && config.InboxReview)
        {
            client.Send(new { cmd = "inbox_review_next" });
            openReviewAfterDrop = DateTime.UtcNow.AddMinutes(3);
        }
        _ = Task.Run(() =>
        {
            string? moved = null, failure = null;
            try
            {
                Directory.CreateDirectory(targetRoot);
                string target = FreeName(Path.Combine(targetRoot, Path.GetFileName(d.LocalFolder.TrimEnd(Path.DirectorySeparatorChar))));
                MoveFolder(d.LocalFolder, target);
                moved = target;
                // (the download's own folder, now empty)
                string? holder = Path.GetDirectoryName(d.LocalFolder);
                if (holder != null && Directory.Exists(holder) && !Directory.EnumerateFileSystemEntries(holder).Any()) Directory.Delete(holder);
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                CrashLog.Mark($"plugin {s.Plugin.Manifest.Id}: can't move {d.LocalFolder}: {ex.Message}");
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (moved != null)
                {
                    d.State = "moved";
                    d.MovedTo = moved;
                    CrashLog.Mark($"plugin {s.Plugin.Manifest.Id}: {d.Folder.Name} downloaded, moved to {moved}");
                    ShowToast(loc.Format(toInbox ? "source.downloaded_review" : "source.downloaded_to", d.Folder.Name, targetRoot));
                    if (toInbox && connected) client.Send(new { cmd = "inbox_check" });
                }
                else
                {
                    d.State = "failed";
                    d.Message = failure ?? "";
                    ShowToast(loc.Format("source.move_failed", d.Folder.Name, failure ?? ""));
                }
                desktopWindow?.FindMusic.Refresh();
            }));
        });
    }

    /// <summary>A folder moved whole (copied and deleted when it goes to another drive).</summary>
    private static void MoveFolder(string from, string to)
    {
        if (string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(from, to);
            return;
        }
        foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: false);
        Directory.Delete(from, recursive: true);
    }

    // ================================================================ TV mode: menus

    private MusicSource? tvSource;   // its menus are open (it isn't stopped meanwhile)
    private DispatcherTimer? tvSearchWait;

    private string SourceTitle(MusicSource s) => s.Plugin.Manifest.Name;

    private void OpenSourceTv(MusicSource s, string query)
    {
        PluginInfo plugin = s.Plugin;
        tvSource = s;
        if (!SourceAllowed(plugin))
        {
            menuPopup.Show(SourceTitle(s), new List<PopupItem>
            {
                new() { Label = loc.Format("source.allow", plugin.Manifest.Name), Activate = () =>
                {
                    AllowSource(plugin);
                    OpenSourceTv(s, query);
                } },
                new() { Label = loc["tags.cancel"], Activate = () => { tvSource = null; } },
            });
            return;
        }
        if (!PluginSettings.Ready(plugin))
        {
            ShowSourceSettingsTv(plugin, () => OpenSourceTv(s, query));
            return;
        }
        if (!s.Running) ConnectSource(s);
        if (query.Length > 0)
        {
            s.Search(query);
            WaitForResultsTv(s);
        }
        else ShowSourceHomeTv(s);
    }

    private string SourceStateText(MusicSource s) => s.State switch
    {
        "online" => loc.Format("source.state_online", s.UserName),
        "connecting" or "starting" => loc["source.state_connecting"],
        "failed" => loc["source.state_failed"] + (s.StatusMessage.Length > 0 ? ": " + s.StatusMessage : ""),
        _ => loc["source.state_off"],
    };

    private void ShowSourceHomeTv(MusicSource s, int selected = 0)
    {
        tvSource = s;
        List<PopupItem> items = new()
        {
            new() { Label = loc["source.search"], Value = () => s.Query, Activate = () => AskSourceSearchTv(s) },
        };
        if (s.Results.Count > 0 || s.Searching)
            items.Add(new() { Label = loc["source.results"], Value = () => s.Searching ? loc["source.searching_short"] : s.Results.Count.ToString(), Activate = () => ShowResultsTv(s) });
        items.Add(new() { Label = loc["source.downloads"], Value = () => DownloadsSummary(s), Activate = () => ShowDownloadsTv(s) });
        if (s.Plugin.CanShare)
            items.Add(new() { Label = loc["source.uploads"], Value = () => UploadsSummaryTv(s), Activate = () => ShowUploadsTv(s) });
        items.Add(new() { Label = loc["source.status"], Value = () => SourceStateText(s), KeepOpen = true, Activate = () => { } });
        if (s.Plugin.CanShare)
            items.Add(new() { Label = loc["source.sharing"], Value = () => SharingText(s), KeepOpen = true, Activate = () => { } });
        items.Add(new() { Label = loc["plugin.settings"], Value = () => "›", IsGroup = true, Activate = () => ShowSourceSettingsTv(s.Plugin, () => ShowSourceHomeTv(s, 4)) });
        if (s.Running)
            items.Add(new() { Label = loc["source.disconnect"], Activate = () => { s.Stop(); tvSource = null; } });
        else
            items.Add(new() { Label = loc["source.connect"], Activate = () => { ConnectSource(s); ShowSourceHomeTv(s); } });
        menuPopup.Show(SourceTitle(s), items, selected);
    }

    private string DownloadsSummary(MusicSource s)
    {
        int active = s.Downloads.Count(d => d.Active);
        return active > 0 ? loc.Format("source.active", active) : s.Downloads.Count.ToString();
    }

    private string SharingText(MusicSource s) =>
        !PluginSettings.GetBool(s.Plugin, "share") ? loc["source.not_sharing"]
        : s.Online ? loc.Format("source.sharing_count", s.SharedFiles, s.SharedFolders) + (s.Uploading > 0 ? " · " + loc.Format("source.uploading", s.Uploading) : "")
        : loc["source.sharing_when_online"];

    private void AskSourceSearchTv(MusicSource s)
    {
        ((IScreenHost)this).ShowTextEntry(loc.Format("source.search_title", s.Plugin.Manifest.Name), s.Query, text =>
        {
            if (text.Trim().Length == 0) return;
            if (!s.Running) ConnectSource(s);
            s.Search(text);
            WaitForResultsTv(s);
        }, null, () => ShowSourceHomeTv(s));
    }

    /// <summary>A search: its results shown when it ends, or after a few seconds once enough came.</summary>
    private void WaitForResultsTv(MusicSource s)
    {
        ShowToast(loc.Format("source.searching", s.Query));
        DateTime since = DateTime.UtcNow;
        string? id = s.SearchId;
        tvSearchWait?.Stop();
        tvSearchWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        tvSearchWait.Tick += (_, _) =>
        {
            double seconds = (DateTime.UtcNow - since).TotalSeconds;
            bool ready = !s.Searching || (seconds > 6 && s.Results.Count >= 10) || seconds > 25 || s.State == "failed";
            if (s.SearchId != id || !ready) return;
            tvSearchWait?.Stop();
            if (menuPopup.IsOpen && tvSource != s) return;   // (another menu is in use: the results wait under Find music)
            if (s.State == "failed") ShowSourceHomeTv(s);
            else ShowResultsTv(s);
        };
        tvSearchWait.Start();
    }

    private void ShowResultsTv(MusicSource s, int selected = 0)
    {
        tvSource = s;
        List<SourceFolder> best = s.Results.OrderByDescending(f => f.Rank).ThenBy(f => f.Order).Take(80).ToList();
        List<PopupItem> items = new();
        if (s.Searching)
            items.Add(new() { Label = loc.Format("source.more_coming", s.Results.Count), Activate = () => ShowResultsTv(s) });
        if (best.Count == 0)
            items.Add(new() { Label = s.Searching ? loc["source.searching_short"] : loc["source.nothing"], Activate = () => AskSourceSearchTv(s) });
        foreach (SourceFolder f in best)
        {
            SourceFolder folder = f;
            string where = f.Parent.Length > 0 ? f.Parent + " › " + f.Name : f.Name;
            items.Add(new()
            {
                Label = where,
                Value = () => $"{folder.Quality} · {folder.AudioCount} · " + (folder.FreeSlot ? "✓" : loc.Format("source.queue_short", folder.Queue)),
                Activate = () => ShowFolderTv(s, folder, best.IndexOf(folder) + (s.Searching ? 1 : 0)),
            });
        }
        items.Add(new() { Label = loc["source.search_again"], Activate = () => AskSourceSearchTv(s) });
        menuPopup.Show(loc.Format("source.results_for", s.Query), items, selected);
    }

    private void ShowFolderTv(MusicSource s, SourceFolder f, int back)
    {
        List<PopupItem> items = new()
        {
            new() { Label = loc["source.download_album"], Value = () => MusicSource.FormatSize(f.Size), Activate = () =>
            {
                s.Download(f);
                ShowToast(loc.Format("source.download_started", f.Name));
                ShowResultsTv(s, back);
            } },
            new() { Label = loc["source.from_user"], Value = () => f.User, KeepOpen = true, Activate = () => { } },
            new() { Label = loc["source.quality"], Value = () => f.Quality, KeepOpen = true, Activate = () => { } },
            new() { Label = loc["source.their_queue"], Value = () => f.FreeSlot ? loc["source.free_slot"] : loc.Format("source.queue_short", f.Queue), KeepOpen = true, Activate = () => { } },
        };
        foreach (SourceFile file in f.Files.Where(x => x.IsAudio).OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).Take(40))
            items.Add(new() { Label = file.FileName, Value = () => MusicSource.FormatSize(file.Size), KeepOpen = true, Activate = () => { } });
        items.Add(new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowResultsTv(s, back) });
        menuPopup.Show(f.Name, items);
    }

    private void ShowDownloadsTv(MusicSource s, int selected = 0)
    {
        tvSource = s;
        List<PopupItem> items = new();
        foreach (SourceDownload d in s.Downloads)
        {
            SourceDownload download = d;
            items.Add(new()
            {
                Label = d.Folder.Name,
                Value = () => DownloadState(download),
                Activate = () => DownloadMenuTv(s, download),
            });
        }
        if (items.Count == 0) items.Add(new() { Label = loc["source.no_downloads"], Activate = () => ShowSourceHomeTv(s) });
        items.Add(new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowSourceHomeTv(s, 2) });
        menuPopup.Show(loc["source.downloads"], items, selected);
    }

    private string UploadsSummaryTv(MusicSource s)
    {
        int sending = s.Uploads.Count(u => u.Active);
        return sending > 0 ? loc.Format("source.tab_uploads_active", sending) : s.Uploads.Count.ToString();
    }

    private string UploadStateTv(SourceUpload u) => u.State switch
    {
        "queued" => loc["source.upload_queued"],
        "sending" => loc.Format("source.upload_sending", (int)(u.Fraction * 100)),
        "done" => loc["source.upload_done"],
        "cancelled" => loc["source.upload_cancelled"],
        _ => loc["source.upload_failed"],
    };

    private void ShowUploadsTv(MusicSource s, int selected = 0)
    {
        tvSource = s;
        List<PopupItem> items = new();
        foreach (SourceUpload u in s.Uploads.Take(60))
        {
            SourceUpload upload = u;
            items.Add(new() { Label = MusicSource.LastPart(u.File), Value = () => u.User + " · " + UploadStateTv(upload), Activate = () => UploadMenuTv(s, upload) });
        }
        if (s.Uploads.Any(u => !u.Active))
            items.Add(new() { Label = loc["source.clear_history"], Activate = () => { s.ClearUploadHistory(); ShowUploadsTv(s); } });
        if (items.Count == 0) items.Add(new() { Label = loc["source.no_uploads"], Activate = () => ShowSourceHomeTv(s) });
        items.Add(new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowSourceHomeTv(s, 2) });
        menuPopup.Show(loc["source.uploads"], items, selected);
    }

    private void UploadMenuTv(MusicSource s, SourceUpload u)
    {
        int index = s.Uploads.IndexOf(u);
        bool banned = s.Banned.Contains(u.User);
        List<PopupItem> items = new()
        {
            new() { Label = u.User, Value = () => UploadStateTv(u), KeepOpen = true, Activate = () => { } },
        };
        if (u.Active) items.Add(new() { Label = loc["source.cancel"], Activate = () => { s.CancelUpload(u); ShowUploadsTv(s, index); } });
        items.Add(new()
        {
            Label = banned ? loc["source.unban"] : loc["source.ban"],
            Activate = () =>
            {
                if (banned) s.Unban(u.User); else { s.Ban(u.User); ShowToast(loc.Format("source.banned_toast", u.User)); }
                ShowUploadsTv(s, index);
            },
        });
        items.Add(new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowUploadsTv(s, index) });
        menuPopup.Show(MusicSource.LastPart(u.File), items);
    }

    private void DownloadMenuTv(MusicSource s, SourceDownload d)
    {
        int index = s.Downloads.IndexOf(d);
        List<PopupItem> items = new()
        {
            new() { Label = loc["source.state"], Value = () => DownloadState(d), KeepOpen = true, Activate = () => { } },
        };
        if (d.Active) items.Add(new() { Label = loc["source.cancel"], Activate = () => { s.Cancel(d); ShowDownloadsTv(s, index); } });
        if (d.State is "failed" or "cancelled") items.Add(new() { Label = loc["source.retry"], Activate = () => { s.Retry(d); ShowDownloadsTv(s); } });
        if (!d.Active) items.Add(new() { Label = loc["source.forget"], Activate = () => { s.Forget(d); ShowDownloadsTv(s); } });
        items.Add(new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowDownloadsTv(s, index) });
        menuPopup.Show(d.Folder.Name, items);
    }

    /// <summary>"42% · 3 of 12", "waiting (12th)", "in the review"...</summary>
    public string DownloadState(SourceDownload d) => d.State switch
    {
        "queued" => loc["source.d_queued"],
        "waiting" => d.Place > 0 ? loc.Format("source.d_waiting_place", d.Place) : loc["source.d_waiting"],
        "downloading" => loc.Format("source.d_progress", (int)Math.Round(d.Fraction * 100), d.FilesDone, d.Files) + (d.Speed > 0 ? " · " + MusicSource.FormatSize((long)d.Speed) + "/s" : ""),
        "done" => loc["source.d_done"],
        "moved" => loc["source.d_moved"],
        "cancelled" => loc["source.d_cancelled"],
        _ => loc["source.d_failed"] + (d.Message.Length > 0 ? ": " + d.Message : ""),
    };


    /// <summary>A plugin's settings, as a menu (each one: typed, or switched).</summary>
    private void ShowSourceSettingsTv(PluginInfo plugin, Action? done, int selected = 0)
    {
        List<PopupItem> items = new();
        for (int i = 0; i < plugin.Manifest.Settings.Count; i++)
        {
            PluginSetting setting = plugin.Manifest.Settings[i];
            int index = i;
            string title = PluginService.Localized(setting.Title, loc.Language, setting.Id);
            if (setting.Type == "choice" && setting.Options.Count > 0)
            {
                items.Add(new()
                {
                    Label = title, Value = () => PluginSettings.Display(plugin, setting, loc), KeepOpen = true,
                    Change = d =>
                    {
                        int at = setting.Options.FindIndex(o => o.Value.Equals(PluginSettings.Get(plugin, setting.Id), StringComparison.OrdinalIgnoreCase));
                        int next = ((Math.Max(at, 0) + d) % setting.Options.Count + setting.Options.Count) % setting.Options.Count;
                        SetSourceSetting(plugin, setting.Id, setting.Options[next].Value);
                    },
                    Activate = () =>
                    {
                        int at = setting.Options.FindIndex(o => o.Value.Equals(PluginSettings.Get(plugin, setting.Id), StringComparison.OrdinalIgnoreCase));
                        SetSourceSetting(plugin, setting.Id, setting.Options[(Math.Max(at, 0) + 1) % setting.Options.Count].Value);
                    },
                });
                continue;
            }
            if (setting.Type == "toggle")
            {
                items.Add(new()
                {
                    Label = title, Value = () => PluginSettings.Display(plugin, setting, loc), KeepOpen = true,
                    Activate = () => SetSourceSetting(plugin, setting.Id, PluginSettings.GetBool(plugin, setting.Id) ? "false" : "true"),
                });
                continue;
            }
            if (setting.Type == "folder")
            {
                // a folder: Windows' folder picker (its current one first)
                items.Add(new()
                {
                    Label = title, Value = () => PluginSettings.Display(plugin, setting, loc),
                    Activate = () =>
                    {
                        Microsoft.Win32.OpenFolderDialog pick = new() { Title = title };
                        string now = PluginSettings.Get(plugin, setting.Id);
                        if (Directory.Exists(now)) pick.InitialDirectory = now;
                        if (pick.ShowDialog() == true) SetSourceSetting(plugin, setting.Id, pick.FolderName);
                        ShowSourceSettingsTv(plugin, done, index);
                    },
                });
                continue;
            }
            items.Add(new()
            {
                Label = title, Value = () => PluginSettings.Display(plugin, setting, loc),
                Activate = () => ((IScreenHost)this).ShowTextEntry(title, setting.Type == "password" ? "" : PluginSettings.Get(plugin, setting.Id), text =>
                {
                    SetSourceSetting(plugin, setting.Id, text.Trim());
                    ShowSourceSettingsTv(plugin, done, index);
                }, null, () => ShowSourceSettingsTv(plugin, done, index)),
            });
        }
        if (done != null)
            items.Add(new() { Label = PluginSettings.Ready(plugin) ? loc["source.continue"] : loc["source.fill_in"], Activate = () =>
            {
                if (PluginSettings.Ready(plugin)) done();
                else ShowSourceSettingsTv(plugin, done);
            } });
        menuPopup.Show(loc.Format("plugin.settings_of", plugin.Manifest.Name), items, selected);
    }
}
