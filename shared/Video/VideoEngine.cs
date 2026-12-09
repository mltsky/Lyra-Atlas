using System.Runtime.InteropServices;
using System.Text;
using LibVLCSharp.Shared;

namespace HtpcVideo;

/// <summary>
/// The VLC engine (LibVLCSharp). Plays almost any video file, DVD and Blu-ray folders, disc images (.iso) and discs in a drive,
/// with DVD titles and chapters, audio and subtitle tracks and hardware decoding.
/// Commercial DVDs are encrypted: VLC's Windows build includes libdvdcss, which decrypts them. Blu-ray discs with AACS
/// protection need extra files (KEYDB.cfg) that are not included.
/// </summary>
public static class VideoEngine
{
    /// <summary>Which version of the video code is running (written to trace.log, to tell an old build from a new one).</summary>
    public const string Build = "videos-11: GPL VLC package only; installed VLC as a fallback";

    /// <summary>Lines for the app's trace.log (set by the app).</summary>
    public static Action<string>? Trace { get; set; }

    public static void Mark(string text)
    {
        try { Trace?.Invoke("vídeo: " + text); } catch { /* ignore */ }
    }

    private static LibVLC? lib;
    private static string lastKey = "";

    public static string? LoadError { get; private set; }

    public static LibVLC? Lib => lib;

    private static readonly object loadLock = new();
    private static readonly Queue<string> recentLog = new();

    /// <summary>VLC's last messages (warnings and errors), to show and save when something cannot be played.</summary>
    public static string RecentLog
    {
        get { lock (recentLog) return string.Join(Environment.NewLine, recentLog); }
    }

    public static void ClearLog()
    {
        lock (recentLog) recentLog.Clear();
    }

    // Everything VLC says (debug too) for a few seconds after a disc starts opening: saved to vlc-log.txt, to see why
    // VLC's DVD reader refuses a disc.
    private static readonly List<string> openLog = new();
    private static DateTime captureUntil = DateTime.MinValue;

    private static int subtitleLines;

    private static bool IsAboutSubtitles(string? module, string? message)
    {
        string m = (module ?? "").ToLowerInvariant(), t = (message ?? "").ToLowerInvariant();
        if (m is "subtitle" or "subsdec" or "subsusf" or "subsvtt" or "freetype" or "libass" or "spudec" or "tx3g" or "scte27") return true;
        return (t.Contains("subtitle") || t.Contains("sub-file") || t.Contains("spu") || t.Contains("slave") || t.Contains(".srt"))
            && !t.Contains("audio");
    }

    public static void StartCapture()
    {
        subtitleLines = 0;
        lock (openLog)
        {
            openLog.Clear();
            captureUntil = DateTime.Now.AddSeconds(10);
        }
    }

    public static string CapturedLog
    {
        get { lock (openLog) return string.Join(Environment.NewLine, openLog); }
    }

    /// <summary>False when VLC's DVD reader (libdvdnav) is not among the VLC files next to the app.</summary>
    public static bool HasDvdReader { get; private set; } = true;

    /// <summary>The VLC folder in use (the app's own, or an installed VLC when the app's has no DVD reader).</summary>
    public static string VlcFolder { get; private set; } = "";

    private static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "libvlc", Environment.Is64BitProcess ? "win-x64" : "win-x86");

    private static bool HasDvdnav(string folder) => File.Exists(Path.Combine(folder, "plugins", "access", "libdvdnav_plugin.dll"));

    /// <summary>
    /// The VLC to load: the app's own; or, when that one has no DVD reader, an installed VLC of the same kind (64-bit) that
    /// has one. It still plays inside the app: only VLC's files are borrowed.
    /// </summary>
    private static string ChooseVlcFolder()
    {
        string bundled = BundledFolder;
        if (HasDvdnav(bundled) || !OperatingSystem.IsWindows())
        {
            Mark("VLC: usando o do app em " + bundled);
            return bundled;
        }
        List<string> candidates = new();
        try
        {
            using var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
            if (key?.GetValue("InstallDir") is string dir) candidates.Add(dir);
        }
        catch { /* ignore */ }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC"));
        foreach (string c in candidates)
        {
            if (File.Exists(Path.Combine(c, "libvlc.dll")) && HasDvdnav(c))
            {
                // only a VLC 3 (the version the app is made for): a VLC 4 test version would not work with it
                string version = "?";
                try { version = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(c, "libvlc.dll")).FileVersion ?? "?"; }
                catch { /* unknown */ }
                if (!version.StartsWith("3."))
                {
                    Mark($"VLC instalado em {c} é a versão {version}: não serve (precisa ser 3.x)");
                    continue;
                }
                Mark($"VLC do app sem leitor de DVD: usando o VLC instalado em {c} (versão {version})");
                return c;
            }
        }
        return bundled;
    }

    /// <summary>Is VLC's DVD reader (libdvdnav) among the VLC files in use?</summary>
    private static void CheckDiscPlugins()
    {
        try
        {
            string root = Path.Combine(VlcFolder == "" ? BundledFolder : VlcFolder, "plugins");
            foreach (string name in new[] { @"access\libdvdnav_plugin.dll", @"access\libdvdread_plugin.dll", @"access\liblibbluray_plugin.dll", @"demux\libplaylist_plugin.dll" })
                Mark($"VLC: {name}: {(File.Exists(Path.Combine(root, name)) ? "presente" : "FALTANDO")}");
            HasDvdReader = File.Exists(Path.Combine(root, "access", "libdvdnav_plugin.dll"));
            int count = Directory.Exists(root) ? Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories).Length : 0;
            Mark($"VLC: {count} módulos em {root}");
        }
        catch { /* ignore */ }
    }

    private static bool coreReady;

    /// <summary>Loads VLC's files (once): the same VLC for videos and for the player's own music engine.</summary>
    private static void InitCore()
    {
        if (coreReady) return;
        VlcFolder = ChooseVlcFolder();
        if (VlcFolder == BundledFolder) Core.Initialize();
        else Core.Initialize(VlcFolder);
        coreReady = true;
    }

    /// <summary>
    /// Makes VLC's files ready without creating the video engine (the music engine of the standalone player makes its own
    /// LibVLC, so changing a video setting never stops the music). False if VLC's files are missing.
    /// </summary>
    public static bool EnsureCore()
    {
        lock (loadLock)
        {
            try
            {
                InitCore();
                return true;
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Loads VLC in the background when the app starts, so the first video opens quickly.</summary>
    public static void Prewarm(VideoSettings settings) => Task.Run(() => EnsureLoaded(settings));

    /// <summary>Loads VLC (once). False (and <see cref="LoadError"/>) if the VLC files are missing.</summary>
    public static bool EnsureLoaded(VideoSettings settings)
    {
        lock (loadLock) return EnsureLoadedCore(settings);
    }

    private static bool EnsureLoadedCore(VideoSettings settings)
    {
        int scale = Math.Clamp(settings.SubtitleScale, 30, 300);
        string key = scale + "|" + settings.SubtitleLook + "|" + settings.HardwareDecoding;
        if (lib != null && key == lastKey) return true;
        try
        {
            InitCore();
            lib?.Dispose();
            List<string> options = new()
            {
                "--no-video-title-show",
                "--no-snapshot-preview",
                "--no-sub-autodetect-file",   // the app finds the subtitle files itself (VideoPlayerView.FindSidecarSubtitles): VLC's search missed many
                "--sub-text-scale=" + scale,
                "--aout=mmdevice,directsound",
                "--avcodec-hw=" + (settings.HardwareDecoding ? "any" : "none"),
                "--verbose=2",   // debug messages too, kept only while a disc opens (see StartCapture)
            };
            // How subtitles look: white with an outline (VLC's default), on a dark box, or yellow
            if (settings.SubtitleLook == "box")
            {
                options.Add("--freetype-background-opacity=170");
                options.Add("--freetype-background-color=0");
                options.Add("--freetype-outline-thickness=0");
            }
            else if (settings.SubtitleLook == "yellow")
            {
                options.Add("--freetype-color=16776960");
            }
            lib = new LibVLC(options.ToArray());
            if (lastKey == "") CheckDiscPlugins();
            lib.Log += (_, e) =>
            {
                if (DateTime.Now < captureUntil)
                {
                    lock (openLog)
                    {
                        if (openLog.Count < 3000) openLog.Add($"{e.Level}: {e.Module}: {e.Message}");
                    }
                }
                // the first seconds of a video: what VLC says about subtitles goes to the trace (why one does not show)
                if (DateTime.Now < captureUntil && subtitleLines < 40 && IsAboutSubtitles(e.Module, e.Message))
                {
                    subtitleLines++;
                    Mark($"VLC {e.Level}: {e.Module}: {e.Message}");
                }
                if (e.Level < LogLevel.Warning) return;
                lock (recentLog)
                {
                    recentLog.Enqueue($"{e.Level}: {e.Module}: {e.Message}");
                    while (recentLog.Count > 40) recentLog.Dequeue();
                }
            };
            lastKey = key;
            LoadError = null;
            return true;
        }
        catch (Exception ex)
        {
            LoadError = ex.Message;
            lib = null;
            return false;
        }
    }

    /// <summary>
    /// The ways to open a part, best first. DVD folders and VIDEO_TS / .IFO files go through VLC's DVD reader (dvd://),
    /// Blu-ray folders through its Blu-ray reader (bluray://); a disc image is tried as a DVD, then as a Blu-ray, then as a file.
    /// The player moves to the next one when VLC cannot open the current one.
    /// </summary>
    public static List<string> Locations(VideoPart part)
    {
        string path = part.Path;
        List<string> list = new();
        // dvd:///K:/Music/My%20Movie/ : three slashes (no host) and the path encoded like a file:// address, which VLC decodes.
        // (Uri.AbsolutePath gives "K:/..." without the leading slash: with only "dvd://" VLC read "K:" as a host name and
        // the DVD reader never got the folder.)
        string Mrl(string scheme, string p, bool folder)
        {
            string uri = new Uri(p).AbsoluteUri;             // file:///K:/Music/My%20Movie
            uri = uri.Substring("file://".Length);           // /K:/Music/My%20Movie
            if (!uri.StartsWith('/')) uri = "/" + uri;
            if (folder && !uri.EndsWith('/')) uri += "/";
            return scheme + "://" + uri;
        }
        // the same place by its short DOS name (K:\Music\PERFUM~1\...): plain ASCII, for when the DVD reader cannot open a
        // path with Japanese, Korean... letters
        // the way VLC's own "Open disc" writes it: plain path, forward slashes, nothing encoded
        void AddPlain(string scheme, string p, bool folder)
        {
            string plain = p.Replace('\\', '/');
            if (folder && !plain.EndsWith('/')) plain += "/";
            string mrl = scheme + ":///" + plain;
            if (!list.Contains(mrl)) list.Add(mrl);
        }
        void AddShort(string scheme, string p, bool folder)
        {
            string shortPath = ShortPath(p);
            if (!shortPath.Equals(p, StringComparison.OrdinalIgnoreCase)) list.Add(Mrl(scheme, shortPath, folder));
        }
        switch (part.Source)
        {
            case SourceKind.Drive:
                string root = path.Replace('\\', '/');
                if (!root.EndsWith('/')) root += "/";
                bool bluray = VideoLibrary.DiscFolderKind(path) == SourceKind.BluRayFolder;
                list.Add((bluray ? "bluray:///" : "dvd:///") + root);
                list.Add((bluray ? "dvd:///" : "bluray:///") + root);
                break;
            case SourceKind.DvdFolder:
                string dvd = DvdRoot(path);
                list.Add(Mrl("dvd", dvd, folder: true));
                AddPlain("dvd", dvd, folder: true);
                AddShort("dvd", dvd, folder: true);
                string videoTs = Path.Combine(dvd, "VIDEO_TS");
                if (Directory.Exists(videoTs)) list.Add(Mrl("dvd", videoTs, folder: true));
                string ifo = File.Exists(Path.Combine(videoTs, "VIDEO_TS.IFO")) ? Path.Combine(videoTs, "VIDEO_TS.IFO") : Path.Combine(dvd, "VIDEO_TS.IFO");
                if (File.Exists(ifo)) list.Add(new Uri(ifo).AbsoluteUri);   // VLC's .IFO reader hands it to the DVD reader
                list.Add(new Uri(dvd).AbsoluteUri);
                break;
            case SourceKind.BluRayFolder:
                list.Add(Mrl("bluray", path, folder: true));
                list.Add(new Uri(path).AbsoluteUri);
                break;
            case SourceKind.Iso:
                list.Add(Mrl("dvd", path, folder: false));
                AddPlain("dvd", path, folder: false);
                AddShort("dvd", path, folder: false);
                list.Add(Mrl("bluray", path, folder: false));
                list.Add(new Uri(path).AbsoluteUri);
                break;
            default:
                list.Add(new Uri(path).AbsoluteUri);
                break;
        }
        return list;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint size);

    /// <summary>The 8.3 name of a file or folder (the same path if the drive keeps no short names).</summary>
    private static string ShortPath(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || path.All(c => c < 128)) return path;
            StringBuilder sb = new(1024);
            uint n = GetShortPathName(path.TrimEnd('\\', '/'), sb, (uint)sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString() : path;
        }
        catch
        {
            return path;
        }
    }

    /// <summary>The folder VLC's DVD reader wants: the one that holds VIDEO_TS (given the VIDEO_TS folder or the movie folder).</summary>
    private static string DvdRoot(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        if (Path.GetFileName(trimmed).Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase))
            return Directory.GetParent(trimmed)?.FullName ?? trimmed;
        return trimmed;
    }

    /// <summary>What VLC opens for a part (attempt = which of <see cref="Locations"/>). menus = start in the disc's own menu.</summary>
    public static Media CreateMedia(VideoPart part, bool menus, int attempt = 0)
    {
        if (lib == null) throw new InvalidOperationException("VLC is not loaded");
        List<string> all = Locations(part);
        string mrl = all[Math.Clamp(attempt, 0, all.Count - 1)];
        // a plain video file: by its path (VLC turns it into an address itself; names with [ ] + # % and the like
        // are where hand-made addresses go wrong)
        if (!part.IsDisc && File.Exists(part.Path))
        {
            Mark($"abrindo {part.Path}");
            return new Media(lib, part.Path, FromType.FromPath);
        }
        Media media = new(lib, mrl, FromType.FromLocation);
        Mark($"abrindo {mrl} (menu do disco: {(menus ? "sim" : "não")}, tentativa {attempt + 1}/{all.Count})");
        if (part.IsDisc && !menus)
        {
            media.AddOption(":no-dvdnav-menu");
            media.AddOption(":no-bluray-menu");
        }
        return media;
    }

    public static int AttemptCount(VideoPart part) => Locations(part).Count;

    public static string FormatTime(long ms)
    {
        if (ms < 0) ms = 0;
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
