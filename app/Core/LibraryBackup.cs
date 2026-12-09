using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using HtpcPlayer.Core.Local;

namespace HtpcPlayer.Core;

/// <summary>A backup of the library: when, why, how many songs, and whether it has the pictures.</summary>
public sealed record BackupInfo(string Path, DateTime When, string Reason, int Songs, long Size, bool Pictures, string Version);

/// <summary>
/// Library backups: one zip with the library (songs and their statistics, playlists, favorites and ratings, soundtrack and
/// classical details, the review), the settings, and (when chosen) the pictures. A restore happens when the app opens again,
/// before anything is read, so nothing running writes over it.
/// </summary>
public static class LibraryBackup
{
    public static string DefaultFolder => Path.Combine(AppConfig.DataDir, "LibraryBackups");
    public static string FolderOf(AppConfig config) => string.IsNullOrWhiteSpace(config.BackupFolder) ? DefaultFolder : config.BackupFolder.Trim();

    private static string PendingFile => Path.Combine(AppConfig.DataDir, "restore-pending.json");
    private const string ManifestName = "backup.json";
    private const string SettingsEntry = "config.json";

    /// <summary>What a restore did when the app opened (the backup's file name), for the toast; null when there was none.</summary>
    public static string? Restored { get; private set; }
    public static bool RestoreFailed { get; private set; }

    /// <summary>The automatic reasons (pruned to the number kept); "manual" backups are only deleted by hand.</summary>
    public static bool IsAutomatic(string reason) => reason != "manual";

    // ---------------------------------------------------------------- what goes in

    private static IEnumerable<(string File, string Entry)> Files(bool pictures)
    {
        string data = AppConfig.DataDir;
        // the app's own files: settings, favorites and ratings, picture choices, romanizations and translations
        if (Directory.Exists(data))
            foreach (string f in Directory.EnumerateFiles(data, "*.json"))
            {
                string name = Path.GetFileName(f);
                if (name.Equals("bridge.json", StringComparison.OrdinalIgnoreCase) || name.Equals(Path.GetFileName(PendingFile), StringComparison.OrdinalIgnoreCase)) continue;
                yield return (f, name);
            }
        // the library: the songs (statistics, playlists), the session, soundtracks, franchises, composers, works, the review
        string library = MusicStore.Dir;
        if (Directory.Exists(library))
            foreach (string f in Directory.EnumerateFiles(library))
                if (Path.GetExtension(f).ToLowerInvariant() is ".json" or ".txt")
                    yield return (f, "library/" + Path.GetFileName(f));
        if (!pictures) yield break;
        foreach ((string dir, string entry) in new[] { (Path.Combine(data, "Artists"), "Artists"), (Path.Combine(library, "covers"), "library/covers"), (Path.Combine(library, "soundtrack_art"), "library/soundtrack_art") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                yield return (f, entry + "/" + Path.GetRelativePath(dir, f).Replace('\\', '/'));
        }
    }

    // ---------------------------------------------------------------- making one

    /// <summary>Makes a backup now (on any thread): reason manual | auto | before-import | before-restore.</summary>
    public static BackupInfo Create(AppConfig config, string reason, int songs, string version, bool pictures)
    {
        string folder = FolderOf(config);
        Directory.CreateDirectory(folder);
        DateTime now = DateTime.Now;
        string path = Path.Combine(folder, $"library-{now:yyyy-MM-dd_HH-mm-ss}-{reason}.zip");
        string temp = path + ".part";
        int skipped = 0;
        using (FileStream stream = File.Create(temp))
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create))
        {
            foreach ((string file, string entry) in Files(pictures))
            {
                try
                {
                    // shared, so the engine can still write the library while it is read (it swaps the whole file in)
                    using FileStream source = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    ZipArchiveEntry e = zip.CreateEntry(entry, entry.StartsWith("Artists/") || entry.Contains("/covers/") || entry.Contains("/soundtrack_art/") ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                    e.LastWriteTime = File.GetLastWriteTime(file);
                    using Stream target = e.Open();
                    source.CopyTo(target);
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
            }
            ZipArchiveEntry manifest = zip.CreateEntry(ManifestName);
            using (Stream m = manifest.Open())
                JsonSerializer.Serialize(m, new Dictionary<string, object>
                {
                    ["date"] = now.ToString("o", CultureInfo.InvariantCulture), ["reason"] = reason, ["songs"] = songs,
                    ["pictures"] = pictures, ["version"] = version,
                });
        }
        File.Move(temp, path, true);
        CrashLog.Mark($"backup ({reason}): {Path.GetFileName(path)}, {songs} músicas" + (skipped > 0 ? $", {skipped} arquivos em uso pulados" : ""));
        return new BackupInfo(path, now, reason, songs, new FileInfo(path).Length, pictures, version);
    }

    /// <summary>The backups in the folder, newest first (zips without the app's manifest are not listed).</summary>
    public static List<BackupInfo> All(AppConfig config)
    {
        List<BackupInfo> list = new();
        string folder = FolderOf(config);
        if (!Directory.Exists(folder)) return list;
        foreach (string f in Directory.EnumerateFiles(folder, "library-*.zip"))
        {
            try
            {
                using ZipArchive zip = ZipFile.OpenRead(f);
                if (zip.GetEntry(ManifestName) is not ZipArchiveEntry entry) continue;
                using Stream s = entry.Open();
                using JsonDocument doc = JsonDocument.Parse(s);
                JsonElement r = doc.RootElement;
                DateTime when = r.TryGetProperty("date", out JsonElement d) && DateTime.TryParse(d.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime w) ? w : File.GetLastWriteTime(f);
                list.Add(new BackupInfo(f, when,
                    r.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() ?? "manual" : "manual",
                    r.TryGetProperty("songs", out JsonElement songs) && songs.TryGetInt32(out int n) ? n : 0,
                    new FileInfo(f).Length,
                    r.TryGetProperty("pictures", out JsonElement p) && p.ValueKind == JsonValueKind.True,
                    r.TryGetProperty("version", out JsonElement v) ? v.GetString() ?? "" : ""));
            }
            catch
            {
                // not readable (being written, damaged): not listed
            }
        }
        return list.OrderByDescending(b => b.When).ToList();
    }

    /// <summary>Only the newest automatic ones are kept (as many as the settings say); the ones made by hand stay.</summary>
    public static void Prune(AppConfig config)
    {
        int keep = Math.Max(1, config.BackupKeep);
        foreach (BackupInfo old in All(config).Where(b => IsAutomatic(b.Reason)).Skip(keep))
        {
            try { File.Delete(old.Path); }
            catch { /* in use: next time */ }
        }
    }

    /// <summary>The newest automatic backup's date (for "every day / week").</summary>
    public static DateTime? LastAutomatic(AppConfig config) => All(config).FirstOrDefault(b => b.Reason == "auto")?.When;

    public static void Delete(BackupInfo backup)
    {
        try { File.Delete(backup.Path); }
        catch (Exception ex) { CrashLog.Mark("backup (apagar): " + ex.Message); }
    }

    // ---------------------------------------------------------------- restoring

    /// <summary>Asks for the restore when the app opens next (settings: the settings too, else only the library).</summary>
    public static void ScheduleRestore(string path, bool settings)
    {
        Directory.CreateDirectory(AppConfig.DataDir);
        File.WriteAllText(PendingFile, JsonSerializer.Serialize(new Dictionary<string, object> { ["path"] = path, ["settings"] = settings }));
    }

    /// <summary>At the start, before the settings and the library are read: a restore asked for is done now.</summary>
    public static void ApplyPending()
    {
        if (!File.Exists(PendingFile)) return;
        string path = "";
        bool settings = false;
        try
        {
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(PendingFile)))
            {
                path = doc.RootElement.TryGetProperty("path", out JsonElement p) ? p.GetString() ?? "" : "";
                settings = doc.RootElement.TryGetProperty("settings", out JsonElement s) && s.ValueKind == JsonValueKind.True;
            }
        }
        catch { /* unreadable: nothing to do */ }
        try { File.Delete(PendingFile); }   // first: a restore that fails is never tried again and again
        catch { }
        if (path.Length == 0 || !File.Exists(path)) { RestoreFailed = path.Length > 0; return; }

        string root = Path.GetFullPath(AppConfig.DataDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            int count = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName == ManifestName || entry.FullName.EndsWith('/')) continue;
                if (!settings && entry.FullName.Equals(SettingsEntry, StringComparison.OrdinalIgnoreCase)) continue;
                string target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the app's folder
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string temp = target + ".restoring";
                entry.ExtractToFile(temp, true);
                File.Move(temp, target, true);
                count++;
            }
            Restored = Path.GetFileName(path);
            CrashLog.Mark($"backup restaurado: {Restored} ({count} arquivos" + (settings ? ", com as configurações)" : ", sem as configurações)"));
        }
        catch (Exception ex)
        {
            RestoreFailed = true;
            CrashLog.Write("restaurar backup", ex);
        }
    }
}
