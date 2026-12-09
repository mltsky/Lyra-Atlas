using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// Memory given back when nothing is seen. Most of what the app holds is pictures (covers in memory, the desktop
// mode's pictures), which only matter while a window shows them: with every window hidden (the tray) or minimized for
// two minutes, the covers kept in memory are let go and the garbage collector compacts what is left, once. A mode
// switch compacts too, a few seconds after (the window left behind still held its pictures).
public partial class MainWindow
{
    private readonly DispatcherTimer memoryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private DateTime unseenSince = DateTime.MaxValue;
    private bool trimmedWhileUnseen;
    private int memoryTicks;

    private void InitMemoryTrim()
    {
        memoryTimer.Tick += (_, _) =>
        {
            // (every minute: over 400 MB the pictures kept in memory go; every 5 minutes the trace says how big the app is,
            // and what's using it — to find what grows)
            ++memoryTicks;
            if (memoryTicks % 2 == 0 && memoryTicks % 10 != 0)
            {
                using System.Diagnostics.Process now = System.Diagnostics.Process.GetCurrentProcess();
                if (now.PrivateMemorySize64 > TrimAbove && !(videoOpen || moviePlayer?.IsOpen == true) && GrewSinceCompact(now.PrivateMemorySize64))
                {
                    covers.TrimMemory();
                    artists.TrimThumbs();
                    Compact("over " + TrimAbove / 1048576 + " MB");
                }
            }
            if (memoryTicks % 10 == 0)
            {
                using System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess();
                // (heap: what .NET's collector holds; outside it: pictures, VLC, WPF's drawing, the browsers — to tell which grows)
                long heap = GC.GetGCMemoryInfo().TotalCommittedBytes;
                CrashLog.Mark($"memory: working set {me.WorkingSet64 / 1048576} MB · private {me.PrivateMemorySize64 / 1048576} MB · managed {GC.GetTotalMemory(false) / 1048576} MB"
                    + $" · heap {heap / 1048576} MB · outside it {Math.Max(0, me.PrivateMemorySize64 - heap) / 1048576} MB · covers {covers.CachedCount}"
                    + $" · artists {artists.CachedCount} · video pictures {HtpcVideo.Ui.VideoSurface.LiveBytes / 1048576} MB · browsers {(videoView != null ? 1 : 0) + (tvView != null ? 1 : 0)}"
                    + $" · movie {(moviePlayer?.IsOpen == true ? "open" : "closed")} · threads {me.Threads.Count} · handles {me.HandleCount}");
                if (me.PrivateMemorySize64 > TrimAbove && GrewSinceCompact(me.PrivateMemorySize64))
                {
                    covers.TrimMemory();
                    artists.TrimThumbs();
                    Compact("over " + TrimAbove / 1048576 + " MB");
                }
            }
            bool seen = (IsVisible && WindowState != WindowState.Minimized)
                        || MiniVisible
                        || (DesktopVisible && desktopWindow!.WindowState != WindowState.Minimized);
            if (seen)
            {
                unseenSince = DateTime.MaxValue;
                trimmedWhileUnseen = false;
                return;
            }
            if (unseenSince == DateTime.MaxValue) unseenSince = DateTime.UtcNow;
            if (!trimmedWhileUnseen && DateTime.UtcNow - unseenSince > TimeSpan.FromMinutes(2))
            {
                trimmedWhileUnseen = true;
                covers.TrimMemory();
                artists.TrimThumbs();
                artists.TrimAll();
                Compact("nothing seen");
            }
        };
        memoryTimer.Start();
    }

    private static long compactedAt;   // the private memory after the last compaction

    /// <summary>Compacting again is worth it only when the app grew by 60 MB since the last one: idle, it sat at its floor
    /// (~700 MB with both windows made) and was compacted every minute for hours, for nothing — a blocking collection and
    /// the working set emptied each time.</summary>
    private static bool GrewSinceCompact(long privateNow) => privateNow > Interlocked.Read(ref compactedAt) + 60L * 1048576;

    private DispatcherTimer? compactSoonTimer;

    /// <summary>After a mode switch: the window left behind let go of its pictures; the memory is compacted a moment later
    /// (one compaction for switches close together).</summary>
    private void CompactSoon()
    {
        compactSoonTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        compactSoonTimer.Stop();
        compactSoonTimer.Tick -= CompactSoonTick;
        compactSoonTimer.Tick += CompactSoonTick;
        compactSoonTimer.Start();
    }

    private void CompactSoonTick(object? sender, EventArgs e)
    {
        compactSoonTimer?.Stop();
        Compact("mode switch");
    }

    /// <summary>Above this (nothing playing a video), the pictures kept in memory are let go.</summary>
    private const long TrimAbove = 400L * 1048576;

    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    private static void Compact(string why)
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            // (a second pass: pictures and other native memory are only let go by their finalizers, which the first ran)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            using System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess();
            // (the pages nothing touches now — the hidden window's pictures, the startup's work — leave the working set:
            // what Task Manager shows. They come back from memory, cheaply, if used again.)
            EmptyWorkingSet(me.Handle);
            me.Refresh();
            Interlocked.Exchange(ref compactedAt, me.PrivateMemorySize64);
            CrashLog.Mark($"memory: compacted ({why}) · managed {GC.GetTotalMemory(false) / 1048576} MB · private {me.PrivateMemorySize64 / 1048576} MB");
        }
        catch
        {
            // (never worth an error)
        }
    }
}
