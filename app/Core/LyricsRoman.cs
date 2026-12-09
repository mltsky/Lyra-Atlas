using System.IO;
using System.Text;
using HtpcPlayer.Lyrics;

namespace HtpcPlayer.Core;

/// <summary>
/// Romanized lyrics, for every mode (the TV mode's lyrics, the mini player's and the desktop's, the lines under the
/// mini player's volume): each line's romanization under it, or only the romanization (Settings › Lyrics › Romanized
/// lyrics). Lines with Latin words too ("君の名は I love you") are romanized all the same, keeping the Latin words.
/// <para>
/// Where they're kept: the romanizer's own cache on disk (each word looked up once), and — when you save them — a second
/// file beside the song, "song.romanized.lrc". A song with that file shows it (you can edit it by hand) instead of the
/// automatic romanization. The romanization can also replace the lyrics themselves (the .lrc, the tags, or both).
/// </para>
/// </summary>
public static class LyricsRoman
{
    /// <summary>The automatic romanization of a line (set by the app: its romanizer; null: not known yet).</summary>
    public static Func<string, string?>? Automatic { get; set; }

    /// <summary>Romanized lyrics shown at all.</summary>
    public static bool On { get; set; }

    /// <summary>Only the romanization shown (the original line where there's none).</summary>
    public static bool Only { get; set; }

    /// <summary>The romanization's size beside the line's (under it).</summary>
    public static double Scale { get; set; } = 0.62;

    /// <summary>Goes up when what's shown changes (a setting, romanizations arrived, a saved file read): views rebuild.</summary>
    public static int Version { get; set; }

    private static string? sideSong;
    private static Dictionary<string, string>? side;   // (from song.romanized.lrc: a line's text → its romanization)

    /// <summary>The file a song's romanized lyrics are saved in.</summary>
    public static string SidecarPath(string songPath) =>
        Path.Combine(Path.GetDirectoryName(songPath) ?? "", Path.GetFileNameWithoutExtension(songPath) + ".romanized.lrc");

    /// <summary>The song playing and its lyrics: its saved romanization read, when it has one.</summary>
    public static void UseSong(string? songPath, LyricsDoc? doc)
    {
        Dictionary<string, string>? found = null;
        try
        {
            if (songPath != null && doc != null && doc.Lines.Count > 0 && File.Exists(songPath))
            {
                string path = SidecarPath(songPath);
                if (!File.Exists(path)) path = Path.ChangeExtension(path, ".txt");
                if (File.Exists(path))
                {
                    LyricsDoc roman = LyricsParser.Parse(File.ReadAllText(path));
                    found = Align(doc, roman);
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("romanized lyrics file: " + ex.Message);
        }
        if (songPath == sideSong && (found?.Count ?? 0) == (side?.Count ?? 0)) return;
        sideSong = songPath;
        side = found;
        Version++;
    }

    /// <summary>The saved file's lines matched to the lyrics': line by line when they have as many, else by their times.</summary>
    private static Dictionary<string, string> Align(LyricsDoc doc, LyricsDoc roman)
    {
        Dictionary<string, string> map = new();
        List<LyricsLine> a = doc.Lines, b = roman.Lines;
        if (a.Count == b.Count)
        {
            for (int i = 0; i < a.Count; i++) Put(a[i].Text, b[i].Text);
            return map;
        }
        foreach (LyricsLine line in a)
        {
            if (line.TimeMs < 0) continue;
            LyricsLine? near = b.Where(x => x.TimeMs >= 0).MinBy(x => Math.Abs(x.TimeMs - line.TimeMs));
            if (near != null && Math.Abs(near.TimeMs - line.TimeMs) < 400) Put(line.Text, near.Text);
        }
        return map;

        void Put(string original, string romanized)
        {
            original = original.Trim();
            romanized = romanized.Trim();
            if (original.Length > 0 && romanized.Length > 0 && !map.ContainsKey(original)) map[original] = romanized;
        }
    }

    /// <summary>A line's romanization to show (null: none, off, or not known yet).</summary>
    public static string? Line(string? text)
    {
        if (!On || string.IsNullOrWhiteSpace(text)) return null;
        string key = text.Trim();
        if (side != null && side.TryGetValue(key, out string? saved))
            return string.Equals(saved, key, StringComparison.Ordinal) ? null : saved;
        if (!Romanizer.NeedsRomanization(key)) return null;
        return Automatic?.Invoke(key);
    }

    /// <summary>What a line shows as its main text: the romanization alone (Only), else the line.</summary>
    public static string Shown(string text) => Only && Line(text) is { } roman ? roman : text;

    /// <summary>A line's romanization under it (null when it's the only text shown, or there's none).</summary>
    public static string? Under(string text) => Only ? null : Line(text);

    /// <summary>
    /// The lyrics romanized, as lyrics again (with the times of synced ones). Lines still being looked up are counted in
    /// <paramref name="missing"/> (kept in their own script meanwhile).
    /// </summary>
    public static string Romanized(LyricsDoc doc, out int missing)
    {
        missing = 0;
        bool wasOn = On;
        On = true;
        try
        {
            StringBuilder sb = new();
            foreach (LyricsLine line in doc.Lines)
            {
                string text = line.Text;
                string shown = text;
                if (Romanizer.NeedsRomanization(text))
                {
                    if (Line(text) is { } roman) shown = roman;
                    else missing++;
                }
                if (doc.IsSynced && line.TimeMs >= 0)
                {
                    TimeSpan t = TimeSpan.FromMilliseconds(line.TimeMs);
                    sb.Append('[').Append(((int)t.TotalMinutes).ToString("00")).Append(':').Append(t.Seconds.ToString("00")).Append('.')
                        .Append((t.Milliseconds / 10).ToString("00")).Append(']');
                }
                sb.Append(shown).Append('\n');
            }
            return sb.ToString().TrimEnd('\n') + "\n";
        }
        finally
        {
            On = wasOn;
        }
    }

    /// <summary>The romanization saved as the song's second file (song.romanized.lrc). Null: saved; else the failure.</summary>
    public static string? SaveSidecar(string songPath, LyricsDoc doc)
    {
        try
        {
            string text = Romanized(doc, out _);
            File.WriteAllText(SidecarPath(songPath), text.Replace("\n", "\r\n"), new UTF8Encoding(false));
            sideSong = null;
            UseSong(songPath, doc);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
