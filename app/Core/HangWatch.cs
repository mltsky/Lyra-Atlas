using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>
/// Watches the screen's thread from the side: when it stops answering for 15 s (the app "frozen"), crash.log gets a line
/// with the time, what the app was last doing (trace.log's last lines) and the process's memory, threads and handles;
/// and another when it answers again. Every 30 minutes trace.log gets the same numbers, so a slow leak shows up over
/// hours. Never touches the screen itself.
/// </summary>
public static class HangWatch
{
    private static long lastAnswer = Environment.TickCount64;
    private static Thread? thread;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint flags);   // 0: GDI objects, 1: USER objects

    public static void Start(Dispatcher dispatcher)
    {
        if (thread != null) return;
        thread = new Thread(() => Watch(dispatcher)) { IsBackground = true, Name = "HangWatch", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        CrashLog.Mark("hang watch: started · " + Numbers());
    }

    private static void Watch(Dispatcher dispatcher)
    {
        bool reported = false;
        long hangStart = 0;
        long nextStats = Environment.TickCount64 + 30 * 60_000;
        while (true)
        {
            try
            {
                Thread.Sleep(2000);
                if (dispatcher.HasShutdownStarted) return;
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => Interlocked.Exchange(ref lastAnswer, Environment.TickCount64)));
                long now = Environment.TickCount64;
                long silent = now - Interlocked.Read(ref lastAnswer);
                if (silent > 15_000 && !reported)
                {
                    reported = true;
                    hangStart = now - silent;
                    Write($"the screen's thread has not answered for {silent / 1000} s · {Numbers()}{Environment.NewLine}last steps:{Environment.NewLine}{LastTrace(25)}");
                }
                else if (silent < 4000 && reported)
                {
                    reported = false;
                    Write($"the screen's thread answers again, after {(now - hangStart) / 1000} s · {Numbers()}");
                }
                if (now > nextStats)
                {
                    nextStats = now + 30 * 60_000;
                    CrashLog.Mark("resources · " + Numbers());
                }
            }
            catch
            {
                // the watch never takes the app down
            }
        }
    }

    /// <summary>Memory, threads, handles, GDI and USER objects (Windows stops drawing a process past 10,000 of either).</summary>
    public static string Numbers()
    {
        try
        {
            using Process p = Process.GetCurrentProcess();
            p.Refresh();
            uint gdi = GetGuiResources(p.Handle, 0), user = GetGuiResources(p.Handle, 1);
            return $"memory {p.WorkingSet64 / 1048576} MB (private {p.PrivateMemorySize64 / 1048576} MB, managed {GC.GetTotalMemory(false) / 1048576} MB) · " +
                   $"threads {p.Threads.Count} · handles {p.HandleCount} · GDI {gdi} · USER {user} · up {(DateTime.Now - p.StartTime):hh\\:mm}";
        }
        catch (Exception e)
        {
            return "numbers unavailable: " + e.Message;
        }
    }

    private static string LastTrace(int lines)
    {
        try
        {
            if (!File.Exists(CrashLog.TracePath)) return "";
            string[] all = File.ReadAllLines(CrashLog.TracePath);
            return string.Join(Environment.NewLine, all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch
        {
            return "";
        }
    }

    private static void Write(string text)
    {
        CrashLog.Mark("hang watch: " + text.Split('\n')[0]);
        CrashLog.Write("hang watch", new HangReport(text));
    }

    private sealed class HangReport : Exception
    {
        public HangReport(string message) : base(message) { }
        public override string ToString() => Message;
    }
}
