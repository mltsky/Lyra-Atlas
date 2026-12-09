using System.IO;

namespace HtpcPlayer.Core;

/// <summary>One version's notes: its heading ("2.13.0 (unreleased)") and its lines of Markdown.</summary>
public sealed record ChangelogRelease(Version Version, string Heading, IReadOnlyList<string> Lines);

/// <summary>
/// The changelog (the repository's CHANGELOG.md, built into the app): read for the "What's new" card after an update,
/// and from the settings.
/// </summary>
public static class Changelog
{
    private static List<ChangelogRelease>? all;

    /// <summary>Every version, the newest first.</summary>
    public static IReadOnlyList<ChangelogRelease> All => all ??= Load();

    private static List<ChangelogRelease> Load()
    {
        try
        {
            using Stream? s = typeof(Changelog).Assembly.GetManifestResourceStream("CHANGELOG.md");
            if (s == null) return new List<ChangelogRelease>();
            using StreamReader reader = new(s);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            CrashLog.Write("changelog", ex);
            return new List<ChangelogRelease>();
        }
    }

    public static List<ChangelogRelease> Parse(string markdown)
    {
        List<ChangelogRelease> releases = new();
        string? heading = null;
        Version? version = null;
        List<string> lines = new();
        void Flush()
        {
            if (heading != null && version != null)
            {
                while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                releases.Add(new ChangelogRelease(version, heading, lines.ToList()));
            }
            lines.Clear();
        }
        foreach (string raw in markdown.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith("## ", StringComparison.Ordinal))
            {
                Flush();
                heading = raw[3..].Trim();
                version = TryVersion(heading.Split(' ')[0]);
                continue;
            }
            if (heading != null && (lines.Count > 0 || raw.Trim().Length > 0)) lines.Add(raw);
        }
        Flush();
        return releases.OrderByDescending(r => r.Version).ToList();
    }

    public static Version? TryVersion(string text)
    {
        string t = text.Trim().TrimStart('v', 'V');
        return Version.TryParse(t, out Version? v) ? v : null;
    }

    /// <summary>The versions after <paramref name="seen"/> up to <paramref name="current"/> (newest first).</summary>
    public static List<ChangelogRelease> Since(string seen, string current)
    {
        Version? from = TryVersion(seen);
        Version? to = TryVersion(current);
        return All.Where(r => (from == null || r.Version > from) && (to == null || r.Version <= to)).ToList();
    }

    /// <summary>The latest versions (for the settings' "What's new"), up to the one running.</summary>
    public static List<ChangelogRelease> Latest(string current, int count = 12)
    {
        Version? to = TryVersion(current);
        return All.Where(r => to == null || r.Version <= to).Take(count).ToList();
    }
}
