// Lyra's media server plugin: started by Lyra (with --lyra and Lyra's process id), it reads commands from its standard
// input and writes what happens to its standard output, one JSON object a line. Nothing else is written to its standard
// output; notes go to its error output (Lyra's trace). It ends when its input closes, when Lyra ends, or on "quit".

using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace LyraServer;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!args.Contains("--lyra"))
        {
            Console.Error.WriteLine("This is Lyra's media server plugin: Lyra starts it (install the .lyraplugin from Lyra).");
            return 2;
        }
        Out.Init(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" });
        WatchParent(args);

        Server server = new();
        using StreamReader input = new(Console.OpenStandardInput(), new UTF8Encoding(false));
        try
        {
            string? line;
            while ((line = await input.ReadLineAsync()) != null)
            {
                if (line.Length == 0 || line[0] != '{') continue;
                JsonElement command;
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(line);
                    command = doc.RootElement.Clone();
                }
                catch (Exception ex)
                {
                    Log.Write("not a command: " + ex.Message);
                    continue;
                }
                string cmd = Json.Str(command, "cmd");
                if (cmd == "quit") break;
                try
                {
                    await server.HandleAsync(cmd, command);
                }
                catch (Exception ex)
                {
                    Log.Write("command " + cmd + ": " + ex);
                    Out.Send(new { type = "notice", message = ex.Message });
                }
            }
        }
        finally
        {
            await server.StopAsync();
        }
        return 0;
    }

    private static void WatchParent(string[] args)
    {
        int at = Array.IndexOf(args, "--lyra");
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out int pid)) return;
        try
        {
            Process parent = Process.GetProcessById(pid);
            Thread watch = new(() =>
            {
                try { parent.WaitForExit(); } catch { /* gone */ }
                Environment.Exit(0);
            }) { IsBackground = true, Name = "parent watch" };
            watch.Start();
        }
        catch
        {
            Environment.Exit(0);
        }
    }
}

/// <summary>Lines of JSON to Lyra (one writer at a time).</summary>
public static class Out
{
    private static StreamWriter? writer;
    private static readonly object gate = new();

    public static void Init(StreamWriter w) => writer = w;

    public static void Send(object message)
    {
        string line = JsonSerializer.Serialize(message);
        lock (gate)
        {
            try { writer?.WriteLine(line); }
            catch { /* Lyra is gone */ }
        }
    }
}

/// <summary>Notes for Lyra's trace (its error output).</summary>
public static class Log
{
    public static void Write(string text)
    {
        try { Console.Error.WriteLine(text); } catch { /* closed */ }
    }
}

public static class Json
{
    public static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static long Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;

    public static double Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    public static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    public static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

    public static Dictionary<string, string> Map(JsonElement e, string name)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty p in v.EnumerateObject())
                map[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString();
        return map;
    }
}
