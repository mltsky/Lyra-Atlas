using Soulseek;
using Directory = Soulseek.Directory;
using File = Soulseek.File;

namespace LyraSoulseek;

/// <summary>
/// What's shared: the library's songs Lyra sends, under names that don't show this computer's folders ("Music\Artist\
/// Album\01 Song.flac": the path from the folder they all share). Searches and browsing see these names; a request is
/// turned back into the real file only when it's one of them. Phrases the server asks to leave out (sent at sign-in)
/// are left out of every answer.
/// </summary>
public sealed class Shares
{
    private sealed record Entry(string Virtual, string Real, long Size, string Lower);

    private volatile List<Entry> entries = new();
    private volatile Dictionary<string, Entry> byName = new(StringComparer.OrdinalIgnoreCase);
    private volatile string[] excluded = Array.Empty<string>();

    public int Files => entries.Count;
    public int Folders => entries.Select(e => DirectoryOf(e.Virtual)).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>The phrases the server asks every client to leave out of what it shares.</summary>
    public void Exclude(IEnumerable<string> phrases) =>
        excluded = phrases.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.ToLowerInvariant()).ToArray();

    /// <summary>The files to share (the real paths; missing ones are skipped). An empty list shares nothing.</summary>
    public void Load(IReadOnlyCollection<string> realPaths)
    {
        List<string> existing = realPaths.Where(p => Path.IsPathFullyQualified(p)).ToList();
        string root = CommonFolder(existing);
        List<Entry> list = new(existing.Count);
        Dictionary<string, Entry> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in existing)
        {
            long size;
            try
            {
                FileInfo info = new(path);
                if (!info.Exists) continue;
                size = info.Length;
            }
            catch
            {
                continue;
            }
            string relative = root.Length > 0 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? path[root.Length..].TrimStart('\\', '/')
                : path.Replace(":", "");
            string name = "Music\\" + relative.Replace('/', '\\');
            if (names.ContainsKey(name)) continue;
            Entry entry = new(name, path, size, name.ToLowerInvariant());
            list.Add(entry);
            names[name] = entry;
        }
        entries = list;
        byName = names;
    }

    /// <summary>The folder all the files are in (so the shared names start below it).</summary>
    private static string CommonFolder(List<string> paths)
    {
        if (paths.Count == 0) return "";
        string first = Path.GetDirectoryName(paths[0]) ?? "";
        string common = first;
        foreach (string p in paths)
        {
            while (common.Length > 0 && !p.StartsWith(common.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                string? up = Path.GetDirectoryName(common.TrimEnd('\\'));
                common = up ?? "";
            }
            if (common.Length == 0) break;
        }
        // (the root of a drive alone isn't hidden: "D:\" is cut, the folders under it stay)
        return common.TrimEnd('\\');
    }

    private static string DirectoryOf(string name)
    {
        int cut = name.LastIndexOf('\\');
        return cut > 0 ? name[..cut] : "";
    }

    private bool Hidden(Entry e) => excluded.Length > 0 && excluded.Any(p => e.Lower.Contains(p));

    /// <summary>The files a search asks for: every word in the name (a "-word" must not be), 250 at most.</summary>
    public List<File> Search(string query)
    {
        string[] words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] want = words.Where(w => !w.StartsWith('-') && w.Length > 1).ToArray();
        string[] not = words.Where(w => w.StartsWith('-') && w.Length > 2).Select(w => w[1..]).ToArray();
        if (want.Length == 0) return new List<File>();
        List<File> found = new();
        foreach (Entry e in entries)
        {
            if (!want.All(w => e.Lower.Contains(w)) || not.Any(w => e.Lower.Contains(w)) || Hidden(e)) continue;
            found.Add(new File(1, e.Virtual, e.Size, Path.GetExtension(e.Virtual)));
            if (found.Count >= 250) break;
        }
        return found;
    }

    /// <summary>Everything, folder by folder (someone browsing).</summary>
    public List<Directory> Browse() =>
        entries.Where(e => !Hidden(e))
            .GroupBy(e => DirectoryOf(e.Virtual), StringComparer.OrdinalIgnoreCase)
            .Select(g => new Directory(g.Key, g.Select(e => new File(1, Path.GetFileName(e.Virtual), e.Size, Path.GetExtension(e.Virtual))).ToList()))
            .ToList();

    /// <summary>The real file behind a shared name (null: not shared).</summary>
    public (string Path, long Size)? Resolve(string name)
    {
        if (!byName.TryGetValue(name.Replace('/', '\\'), out Entry? e) || Hidden(e)) return null;
        return System.IO.File.Exists(e.Real) ? (e.Real, e.Size) : null;
    }
}
