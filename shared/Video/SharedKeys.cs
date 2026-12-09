using System.IO;
using System.Text.Json;

namespace HtpcVideo;

/// <summary>
/// The keys of the information sites (TMDB, Fanart.tv, TheTVDB, OMDb, Discogs, TheAudioDB, OpenSubtitles...) are kept in ONE
/// file both apps read, <c>%AppData%\HtpcShared\keys.json</c>: a key typed in Music Player works in Media Center and the other
/// way round.
/// <para>
/// Each app ties its own settings to the file with a list of fields. <see cref="Pull"/> (when the settings are read) takes
/// what the file has; a key only this app knows (from before the file existed) goes into it. <see cref="Push"/> (when the
/// settings are saved) writes only the keys changed in this app since then, so the other app's newer keys are not overwritten.
/// </para>
/// </summary>
public sealed class SharedKeys
{
    public sealed record Field(string Name, Func<string> Get, Action<string> Set, string Default = "");

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcShared", "keys.json");

    private readonly List<Field> fields;
    private readonly Dictionary<string, string> seen = new(StringComparer.Ordinal);   // each key as last read or written here

    public SharedKeys(IEnumerable<Field> fields) => this.fields = fields.ToList();

    /// <summary>The value to share: a default ("123", the free TheAudioDB key) counts as none.</summary>
    private static string Shared(Field f)
    {
        string v = (f.Get() ?? "").Trim();
        return v == f.Default ? "" : v;
    }

    /// <summary>Takes the keys from the shared file. Returns true if any of this app's settings changed.</summary>
    public bool Pull()
    {
        lock (Gate)
        {
            Dictionary<string, string> file = Read();
            bool changed = false, missing = false;
            foreach (Field f in fields)
            {
                string mine = Shared(f);
                if (file.TryGetValue(f.Name, out string? theirs))
                {
                    theirs = theirs.Trim();
                    if (theirs != mine)
                    {
                        f.Set(theirs.Length == 0 ? f.Default : theirs);
                        changed = true;
                    }
                    seen[f.Name] = theirs;
                }
                else
                {
                    // not in the file yet: this app's key (if it has one) is the first
                    if (mine.Length > 0)
                    {
                        file[f.Name] = mine;
                        missing = true;
                    }
                    seen[f.Name] = mine;
                }
            }
            if (missing) Write(file);
            return changed;
        }
    }

    /// <summary>Writes the keys changed in this app since the last <see cref="Pull"/> / <see cref="Push"/>.</summary>
    public void Push()
    {
        lock (Gate)
        {
            if (seen.Count == 0) Pull();   // saved before ever being read (a new settings file): the file's keys come first
            List<Field> changed = fields.Where(f => !seen.TryGetValue(f.Name, out string? last) || last != Shared(f)).ToList();
            if (changed.Count == 0) return;
            Dictionary<string, string> file = Read();
            foreach (Field f in changed)
            {
                string v = Shared(f);
                file[f.Name] = v;
                seen[f.Name] = v;
            }
            Write(file);
        }
    }

    private static Dictionary<string, string> Read()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) is { } d
                    ? new Dictionary<string, string>(d, StringComparer.Ordinal) : new();
        }
        catch
        {
            // unreadable: as if empty (it is written again whole on the next change)
        }
        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private static void Write(Dictionary<string, string> file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new SortedDictionary<string, string>(file, StringComparer.Ordinal), Json));
            File.Move(temp, FilePath, true);
        }
        catch
        {
            // no write access: each app keeps its own copy
        }
    }
}
