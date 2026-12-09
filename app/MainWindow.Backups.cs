using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Library backups (Settings › Player and library › Backups): made by hand, every day or week, and before an import; a
// restore brings the library (and, if chosen, the settings) back as they were, when the app opens again.
public partial class MainWindow
{
    private DispatcherTimer? backupTimer;
    private bool backupRunning;
    private Action? afterBackup;   // the restore, once the library as it is now is kept
    private string? backupLastText;   // "Last: …" (the folder is read again only when something changed)

    /// <summary>The rows of *Player and library › Backups*.</summary>
    private void AddBackupRows()
    {
        BeginSub("settings.sub.backups");
        AddRow("backup.now", () => backupRunning ? loc["backup.making"] : "…", null, () => StartBackup("manual"));
        AddRow("backup.restore", () => backupLastText ??= LibraryBackup.All(config) is { Count: > 0 } list ? loc.Format("backup.last", BackupWhen(list[0].When)) : loc["backup.none"], null, () => BackupsMenu());
        AddRow("backup.auto", () => loc["value.backup_" + config.BackupAuto], d =>
            config.BackupAuto = CycleOption(new[] { "off", "daily", "weekly" }, config.BackupAuto, d));
        AddRow("backup.keep", () => config.BackupKeep.ToString(CultureInfo.CurrentCulture), d =>
        {
            int[] counts = { 3, 5, 10, 20, 30 };
            int at = Array.IndexOf(counts, config.BackupKeep);
            config.BackupKeep = counts[Wrap(at < 0 ? 2 : at, counts.Length, d)];
        });
        AddRow("backup.before_import", () => OnOff(config.BackupBeforeImport), _ => config.BackupBeforeImport = !config.BackupBeforeImport);
        AddRow("backup.pictures", () => OnOff(config.BackupPictures), _ => config.BackupPictures = !config.BackupPictures);
        AddRow("backup.folder", () => string.IsNullOrWhiteSpace(config.BackupFolder) ? loc["backup.folder_default"] : Shorten(config.BackupFolder, 40), null, BackupFolderMenu);
    }

    private static string BackupWhen(DateTime when) => when.ToString("g", CultureInfo.CurrentCulture);

    private static string BackupSize(long bytes) =>
        bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB"
        : bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.CurrentCulture) + " MB"
        : Math.Max(1, bytes / 1024) + " KB";

    /// <summary>A backup now: the app's engine saves the library first; in the MusicBee mode only the app's own files.</summary>
    private void StartBackup(string reason)
    {
        if (AppMode.Movies) return;
        if (backupRunning) { ShowToast(loc["backup.making"]); return; }
        backupRunning = true;
        config.Save();   // the settings as they are now
        if (reason == "manual") ShowToast(loc["backup.making"]);
        if (client.IsLocal)
        {
            client.Send(new { cmd = "library_backup", reason });
            return;
        }
        int songs = library.Loaded ? library.AllTracks.Count() : 0;
        bool pictures = config.BackupPictures;
        _ = Task.Run(() => LibraryBackup.Create(config, reason, songs, BuildId, pictures)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (t.Exception == null) LibraryBackup.Prune(config);
            else CrashLog.Write("backup", t.Exception);
            OnBackupDone(reason, t.Exception == null, t.Exception?.InnerException?.Message);
        })));
    }

    /// <summary>The engine's answer (backup_done).</summary>
    private void OnBackupDone(JsonElement m) => OnBackupDone(m.Str("reason") ?? "manual", m.Bool("ok"), m.Str("error"));

    private void OnBackupDone(string reason, bool ok, string? error)
    {
        backupRunning = false;
        backupLastText = null;
        Action? then = afterBackup;
        afterBackup = null;
        if (!ok) ShowToast(loc.Format("backup.failed", error ?? ""));
        else if (then != null) { then(); return; }
        else if (reason == "manual") ShowToast(loc["backup.done"]);
        if (page == ScreenId.Settings) RefreshSettings();
    }

    // ---------------------------------------------------------------- automatic

    /// <summary>A few minutes after the app opens, and then every few hours: a backup when the last automatic one is old enough.</summary>
    private void ScheduleAutoBackups()
    {
        if (AppMode.Movies) return;
        if (LibraryBackup.Restored is string restored) ShowToast(loc.Format("backup.restored", restored));
        else if (LibraryBackup.RestoreFailed) ShowToast(loc["backup.restore_failed"]);
        backupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        backupTimer.Tick += (_, _) =>
        {
            backupTimer.Interval = TimeSpan.FromHours(3);
            if (config.BackupAuto is not ("daily" or "weekly") || backupRunning) return;
            TimeSpan every = config.BackupAuto == "weekly" ? TimeSpan.FromDays(7) : TimeSpan.FromDays(1);
            _ = Task.Run(() => LibraryBackup.LastAutomatic(config)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                DateTime? last = t.IsCompletedSuccessfully ? t.Result : null;
                if (last == null || DateTime.Now - last.Value >= every - TimeSpan.FromHours(1)) StartBackup("auto");
            })));
        };
        backupTimer.Start();
    }

    // ---------------------------------------------------------------- the list, restoring

    private void BackupsMenu(int selected = 0)
    {
        List<BackupInfo> list = LibraryBackup.All(config);
        List<PopupItem> items = new()
        {
            new PopupItem { Label = "＋  " + loc["backup.now"], Activate = () => StartBackup("manual") },
        };
        foreach (BackupInfo backup in list)
        {
            BackupInfo b = backup;
            int at = items.Count;
            items.Add(new PopupItem
            {
                Label = BackupWhen(b.When) + "  ·  " + loc["backup.reason_" + (b.Reason is "manual" or "auto" or "before-import" or "before-restore" ? b.Reason.Replace('-', '_') : "manual")],
                Value = () => (b.Songs > 0 ? loc.Format("backup.songs", b.Songs.ToString("N0", CultureInfo.CurrentCulture)) + "  ·  " : "") + BackupSize(b.Size) + (b.Pictures ? "  ·  " + loc["backup.with_pictures"] : ""),
                IsGroup = true,
                Activate = () => BackupOptions(b, at),
            });
        }
        if (list.Count == 0) items.Add(new PopupItem { Label = loc["backup.none"], Activate = () => { } , KeepOpen = true });
        items.Add(new PopupItem { Label = loc["backup.open_folder"], Activate = () => OpenBackupFolder() });
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { } });
        menuPopup.Show(loc["backup.restore"].TrimEnd('…'), items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    private void BackupOptions(BackupInfo b, int at)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["backup.restore_library"], Activate = () => AskRestore(b, false, at) },
            new PopupItem { Label = loc["backup.restore_all"], Activate = () => AskRestore(b, true, at) },
            new PopupItem
            {
                Label = loc["backup.delete"],
                Activate = () => menuPopup.Show(loc["backup.delete_ask"], new List<PopupItem>
                {
                    new() { Label = loc["tags.cancel"], IsBack = true, Activate = () => BackupOptions(b, at) },
                    new() { Label = loc["backup.delete"], Activate = () => { LibraryBackup.Delete(b); backupLastText = null; BackupsMenu(at); } },
                }),
            },
            new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => BackupsMenu(at) },
        };
        menuPopup.Show(BackupWhen(b.When), items);
        RefreshHints();
    }

    /// <summary>Asks first (Cancel first); the library as it is now is kept in a backup of its own before.</summary>
    private void AskRestore(BackupInfo b, bool settings, int at)
    {
        menuPopup.Show(loc.Format(settings ? "backup.restore_all_ask" : "backup.restore_library_ask", BackupWhen(b.When)), new List<PopupItem>
        {
            new() { Label = loc["tags.cancel"], IsBack = true, Activate = () => BackupOptions(b, at) },
            new() { Label = loc["backup.restore_go"], Activate = () => Restore(b, settings) },
        });
        RefreshHints();
    }

    private void Restore(BackupInfo b, bool settings)
    {
        if (backupRunning) { ShowToast(loc["backup.making"]); return; }
        ShowToast(loc["backup.restoring"]);
        // what is here now is kept first (the engine saves the library, then it is zipped): the restore can be undone
        afterBackup = () =>
        {
            LibraryBackup.ScheduleRestore(b.Path, settings);
            RestartApp();
        };
        StartBackup("before-restore");
    }

    /// <summary>Opens the app again: the new one waits for this one to close (and save) before it starts.</summary>
    private void RestartApp()
    {
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("no exe");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--wait-pid=" + Environment.ProcessId) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            CrashLog.Write("reabrir", ex);
            ShowToast(loc["backup.reopen_yourself"]);
            return;
        }
        Close();
    }

    private void BackupFolderMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.root_choose"], Activate = () => PickFolder(loc["backup.folder"], f => { config.BackupFolder = f; config.Save(); backupLastText = null; RefreshSettings(); }) },
            new PopupItem { Label = loc["backup.folder_default"], Activate = () => { config.BackupFolder = ""; config.Save(); backupLastText = null; RefreshSettings(); } },
            new PopupItem { Label = loc["backup.open_folder"], Activate = () => OpenBackupFolder() },
        };
        menuPopup.Show(loc["backup.folder"], items);
        RefreshHints();
    }

    private void OpenBackupFolder()
    {
        string folder = LibraryBackup.FolderOf(config);
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            ShowToast(loc.Format("tools.folder_failed", ex.Message));
        }
    }
}
