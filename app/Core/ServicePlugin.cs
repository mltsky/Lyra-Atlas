using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>
/// A service plugin's program, running while it's used. The app writes commands to its standard input and reads what it
/// says from its standard output, one JSON object a line ({"cmd": ...} in, {"type": ...} out); what it writes to its
/// error output goes to the trace. It belongs to a Windows job that ends it with the app, even if the app crashes; and the
/// program itself is expected to end when its input closes.
/// </summary>
public sealed class ServicePlugin : IDisposable
{
    public PluginInfo Plugin { get; }
    private readonly Dispatcher dispatcher;
    private Process? process;
    private StreamWriter? input;
    private readonly object sendLock = new();
    private int traceLines;

    /// <summary>A message from the program (on the app's thread).</summary>
    public event Action<JsonElement>? Message;

    /// <summary>The program ended (on the app's thread): its exit code.</summary>
    public event Action<int>? Exited;

    public ServicePlugin(PluginInfo plugin, Dispatcher dispatcher)
    {
        Plugin = plugin;
        this.dispatcher = dispatcher;
    }

    public bool Running => process is { HasExited: false };

    /// <summary>The program, checked: inside the plugin's folder, and there.</summary>
    public string? ProgramPath()
    {
        if (Plugin.Manifest.Service is not { } service || string.IsNullOrWhiteSpace(service.Command)) return null;
        string root = Path.GetFullPath(Plugin.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(Plugin.Folder, service.Command));
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
    }

    /// <summary>Starts the program (throws with the reason when it can't).</summary>
    public void Start()
    {
        if (Running) return;
        if (Plugin.Manifest.Service is { } service && service.Protocol > PluginService.ServiceProtocol)
            throw new InvalidOperationException("needs a newer Lyra");
        string path = ProgramPath() ?? throw new FileNotFoundException("the plugin's program is missing", Plugin.Manifest.Service?.Command);
        ProcessStartInfo info = new(path)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Plugin.Folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("--lyra");
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        Process started = Process.Start(info) ?? throw new InvalidOperationException("the plugin's program didn't start");
        ChildJob.Add(started);
        started.EnableRaisingEvents = true;
        input = new StreamWriter(started.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        process = started;
        traceLines = 0;
        CrashLog.Mark($"plugin {Plugin.Manifest.Id}: started ({Path.GetFileName(path)}, pid {started.Id})");

        Thread reader = new(() => ReadOutput(started)) { IsBackground = true, Name = "plugin " + Plugin.Manifest.Id };
        reader.Start();
        Thread errors = new(() => ReadErrors(started)) { IsBackground = true, Name = "plugin " + Plugin.Manifest.Id + " errors" };
        errors.Start();
    }

    private void ReadOutput(Process p)
    {
        try
        {
            string? line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] != '{') continue;
                JsonElement message;
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(line);
                    message = doc.RootElement.Clone();
                }
                catch
                {
                    continue;   // (not JSON: ignored)
                }
                dispatcher.InvokeAsync(() => Message?.Invoke(message));
            }
        }
        catch { /* the program ended */ }
        int code = -1;
        try
        {
            p.WaitForExit(2000);
            code = p.HasExited ? p.ExitCode : -1;
        }
        catch { /* gone */ }
        dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(process, p))
            {
                process = null;
                input = null;
            }
            CrashLog.Mark($"plugin {Plugin.Manifest.Id}: ended ({code})");
            Exited?.Invoke(code);
        });
    }

    private void ReadErrors(Process p)
    {
        try
        {
            string? line;
            while ((line = p.StandardError.ReadLine()) != null)
            {
                // (a chatty program doesn't fill the trace: 400 lines a run)
                if (line.Trim().Length == 0 || Interlocked.Increment(ref traceLines) > 400) continue;
                CrashLog.Mark($"plugin {Plugin.Manifest.Id}: {line}");
            }
        }
        catch { /* the program ended */ }
    }

    /// <summary>A command to the program (ignored when it isn't running).</summary>
    public bool Send(object message)
    {
        lock (sendLock)
        {
            if (input == null || !Running) return false;
            try
            {
                input.WriteLine(JsonSerializer.Serialize(message));
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Mark($"plugin {Plugin.Manifest.Id}: can't write: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>Asks it to end, then ends it if it hasn't within a few seconds.</summary>
    public void Stop(int waitMs = 3000)
    {
        Process? p = process;
        if (p == null) return;
        Send(new { cmd = "quit" });
        lock (sendLock)
        {
            try { input?.Close(); } catch { /* closed */ }
            input = null;
        }
        try
        {
            if (!p.WaitForExit(waitMs)) p.Kill(entireProcessTree: true);
        }
        catch { /* gone */ }
        process = null;
    }

    public void Dispose() => Stop(1500);

    /// <summary>
    /// The Windows job the plugins' programs belong to: when the app ends (closed, or crashed), Windows ends them too.
    /// </summary>
    private static class ChildJob
    {
        private static IntPtr job;

        public static void Add(Process p)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    IntPtr made = CreateJobObject(IntPtr.Zero, null);
                    if (made == IntPtr.Zero) return;
                    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = new();
                    limits.BasicLimitInformation.LimitFlags = 0x2000;   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                    IntPtr buffer = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.StructureToPtr(limits, buffer, false);
                        if (!SetInformationJobObject(made, 9, buffer, (uint)size)) return;   // 9: JobObjectExtendedLimitInformation
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                    job = made;
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("plugin job: " + ex.Message);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
