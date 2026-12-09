using System.IO;
using System.Windows;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// Music dragged onto the window (TV or desktop mode): files and folders of songs are copied into the new-music folder
// (Settings › Library › New music), and that folder is looked at right away, so they go through its usual steps (the review,
// tags, cover, lyrics, organizing). Add-ons (a .zip, a plugin's folder) are still installed as before.
public partial class MainWindow
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".mp4", ".aac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".ape", ".wv", ".aif", ".aiff", ".dsf", ".dff", ".mka", ".alac", ".tta", ".mpc",
    };

    /// <summary>A song, or a folder with songs in it (and no add-on's manifest).</summary>
    private static bool IsMusic(string path)
    {
        try
        {
            if (File.Exists(path)) return AudioExtensions.Contains(Path.GetExtension(path));
            if (!Directory.Exists(path)) return false;
            if (File.Exists(Path.Combine(path, "manifest.json")) || File.Exists(Path.Combine(path, "plugin.json"))) return false;
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any(f => AudioExtensions.Contains(Path.GetExtension(f)));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>What was dropped: the music to the new-music folder, the rest to the add-ons.</summary>
    public void DropFiles(string[] paths)
    {
        List<string> music = paths.Where(IsMusic).ToList();
        List<string> rest = paths.Except(music).ToList();
        if (rest.Count > 0) InstallAddons(rest);
        if (music.Count > 0) AddMusic(music);
    }

    private void AddMusic(List<string> paths)
    {
        string inbox = config.InboxFolder;
        if (string.IsNullOrWhiteSpace(inbox) || !Directory.Exists(inbox))
        {
            ShowToast(loc["drop.no_inbox"]);
            return;
        }
        if (!IsStandalone)
        {
            ShowToast(loc["drop.standalone_only"]);
            return;
        }
        ShowToast(loc.Format("drop.copying", paths.Count));
        // (Settings: review dropped music first — it waits in the review, which opens once it is read)
        if (config.DropReview)
        {
            client.Send(new { cmd = "inbox_review_next" });
            openReviewAfterDrop = DateTime.UtcNow.AddMinutes(3);
        }
        _ = Task.Run(() =>
        {
            int copied = 0;
            string? failure = null;
            foreach (string path in paths)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Copy(path, FreeName(Path.Combine(inbox, Path.GetFileName(path))), overwrite: false);
                        copied++;
                    }
                    else
                    {
                        // a folder: copied whole (its songs, covers, booklets...), under its own name
                        string target = FreeName(Path.Combine(inbox, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))));
                        foreach (string dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
                            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(path, dir)));
                        Directory.CreateDirectory(target);
                        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        {
                            File.Copy(file, Path.Combine(target, Path.GetRelativePath(path, file)), overwrite: false);
                            if (AudioExtensions.Contains(Path.GetExtension(file))) copied++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                    CrashLog.Mark("drop: " + path + ": " + ex.Message);
                }
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ShowToast(failure == null ? loc.Format("drop.copied", copied) : loc.Format("drop.failed", failure));
                if (copied > 0 && connected) client.Send(new { cmd = "inbox_check" });
            }));
        });
    }

    /// <summary>The name, or "name (2)"... when it's taken.</summary>
    private static string FreeName(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "", name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        if (Directory.Exists(path)) { name = Path.GetFileName(path); ext = ""; }
        for (int n = 2; ; n++)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    void Controls.Desktop.IDesktopHost.DropFiles(string[] paths) => DropFiles(paths);
}
