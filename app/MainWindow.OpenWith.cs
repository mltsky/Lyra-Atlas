using System.IO;
using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;

namespace HtpcPlayer;

// "Open with Lyra" (Explorer: right click a song, a few songs or a folder › Open with › Lyra; or Lyra as the songs'
// player): the files come as the command line's arguments — to a new Lyra, or handed to the one already open — and
// play, in place of the queue. With --enqueue (the "Add to Lyra's queue" item) they go to the end of the queue instead.
// Explorer may start one Lyra per file: the files that arrive close together are gathered and played as one list.
public partial class MainWindow
{
    private readonly List<string> openWithFiles = new();
    private bool openWithEnqueue;
    private DispatcherTimer? openWithTimer;

    /// <summary>The command line's songs and folders (not its --options), kept to play.</summary>
    private bool TakeOpenWithFiles(string[] args)
    {
        List<string> found = new();
        // add-on packages (a .lyraplugin double-clicked in Explorer): installed
        List<string> packages = args.Select(a => a.Trim().Trim('"')).Where(a => a.Length > 0 && File.Exists(a) && AddonManager.IsPackage(a)).ToList();
        if (packages.Count > 0) Dispatcher.BeginInvoke(new Action(() => InstallAddons(packages)), DispatcherPriority.ApplicationIdle);
        foreach (string raw in args)
        {
            string arg = raw.Trim().Trim('"');
            if (arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 0) continue;
            if (AddonManager.IsPackage(arg)) continue;
            try
            {
                if (File.Exists(arg))
                {
                    if (IsPlaylistFile(arg)) found.AddRange(ReadPlaylistFile(arg));
                    else if (IsAudio(arg)) found.Add(Path.GetFullPath(arg));
                }
                else if (Directory.Exists(arg))
                    found.AddRange(Directory.EnumerateFiles(arg, "*", SearchOption.AllDirectories).Where(IsAudio).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                CrashLog.Mark("open with: " + arg + ": " + ex.Message);
            }
        }
        if (args.Any(a => a.Trim().Equals("--enqueue", StringComparison.OrdinalIgnoreCase))) openWithEnqueue = true;
        if (found.Count == 0) return packages.Count > 0;
        openWithFiles.AddRange(found);
        if (openWithTimer == null)
        {
            openWithTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            openWithTimer.Tick += (_, _) => PlayOpenWithFiles();
        }
        openWithTimer.Stop();
        openWithTimer.Start();
        return true;
    }

    private static bool IsAudio(string path) => TagIO.AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static bool IsPlaylistFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".m3u" or ".m3u8";

    /// <summary>A playlist file's songs (.m3u / .m3u8: one path a line, relative to the list's folder).</summary>
    private static IEnumerable<string> ReadPlaylistFile(string path)
    {
        string folder = Path.GetDirectoryName(path) ?? "";
        foreach (string line in File.ReadAllLines(path))
        {
            string l = line.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            string full = Path.IsPathRooted(l) ? l : Path.GetFullPath(Path.Combine(folder, l));
            if (File.Exists(full) && IsAudio(full)) yield return full;
        }
    }

    private void PlayOpenWithFiles()
    {
        if (!client.IsConnected)
        {
            return;   // (the player is still starting: the timer tries again)
        }
        openWithTimer?.Stop();
        List<string> files = openWithFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        openWithFiles.Clear();
        bool enqueue = openWithEnqueue;
        openWithEnqueue = false;
        if (files.Count == 0) return;
        CrashLog.Mark($"open with: {files.Count} files ({(enqueue ? "queue" : "play")})");
        if (enqueue)
        {
            client.Send(new { cmd = "queue_last", urls = files });
            ShowToast(loc.Format("openwith.queued", files.Count));
        }
        else
        {
            client.Send(new { cmd = "play_tracks", urls = files, start_index = 0 });
            ShowToast(files.Count == 1 ? loc.Format("openwith.playing_one", Path.GetFileNameWithoutExtension(files[0])) : loc.Format("openwith.playing", files.Count));
        }
    }
}
