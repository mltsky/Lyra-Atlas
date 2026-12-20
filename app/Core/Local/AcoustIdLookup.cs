using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Naming a song by its sound: fpcalc (Chromaprint, shipped in Tools) listens to the file and makes a fingerprint, and
/// AcoustID says which recordings match it. What comes back are MusicBrainz recordings, so the usual tag lookup can go
/// on from there — it works for a song with no tags at all, or tags that are plain wrong.
/// </summary>
public static class AcoustIdLookup
{
    /// <summary>One recording AcoustID knows for the sound: the song, who plays it, and its MusicBrainz ids.</summary>
    public sealed record Match(string Title, string Artist, string Album, string RecordingId, string ReleaseGroupId, double Score);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>fpcalc as it ships with Lyra (beside the app). Empty: it is not there.</summary>
    public static string ToolPath
    {
        get
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "Tools", "fpcalc.exe");
            if (File.Exists(beside)) return beside;
            string plain = Path.Combine(AppContext.BaseDirectory, "fpcalc.exe");
            return File.Exists(plain) ? plain : "";
        }
    }

    /// <summary>What AcoustID said the last time it refused (e.g. "invalid API key").</summary>
    public static string LastError { get; private set; } = "";

    public static void ResetError() => LastError = "";

    public static bool Available => ToolPath.Length > 0;

    /// <summary>The file's fingerprint and how long it is, from fpcalc. Null: it could not be read.</summary>
    public static async Task<(string Fingerprint, int Seconds)?> FingerprintAsync(string path, CancellationToken token)
    {
        if (!Available || !File.Exists(path)) return null;
        ProcessStartInfo start = new(ToolPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-length");
        start.ArgumentList.Add("120");
        start.ArgumentList.Add(path);
        try
        {
            using Process? run = Process.Start(start);
            if (run == null) return null;
            string output = await run.StandardOutput.ReadToEndAsync(token).ConfigureAwait(false);
            await run.WaitForExitAsync(token).ConfigureAwait(false);
            // plain output (every fpcalc version): DURATION=187 and FINGERPRINT=AQAA...
            string print = "";
            double seconds = 0;
            foreach (string line in output.Split('\n'))
            {
                string row = line.Trim();
                if (row.StartsWith("FINGERPRINT=", StringComparison.Ordinal)) print = row.Substring(12);
                else if (row.StartsWith("DURATION=", StringComparison.Ordinal)) double.TryParse(row.Substring(9), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds);
            }
            return print.Length > 0 && seconds > 0 ? (print, (int)Math.Round(seconds)) : null;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("acoustid: fpcalc — " + ex.Message);
            return null;
        }
    }

    /// <summary>What AcoustID knows for that sound, the surest first. Empty: nothing matched (or no key).</summary>
    public static async Task<List<Match>> IdentifyAsync(string path, string apiKey, CancellationToken token)
    {
        List<Match> found = new();
        if (apiKey.Trim().Length == 0) return found;
        if (await FingerprintAsync(path, token).ConfigureAwait(false) is not { } print) return found;
        try
        {
            // (posted: a long fingerprint does not belong in the address)
            using FormUrlEncodedContent form = new(new Dictionary<string, string>
            {
                ["client"] = apiKey.Trim(),
                ["format"] = "json",
                ["meta"] = "recordings releasegroups compress",
                ["duration"] = print.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["fingerprint"] = print.Fingerprint,
            });
            using HttpResponseMessage answer = await Http.PostAsync("https://api.acoustid.org/v2/lookup", form, token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode)
            {
                string reason = "";
                try { using JsonDocument bad = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(token).ConfigureAwait(false)); reason = bad.RootElement.Obj("error")?.Str("message") ?? ""; } catch { }
                CrashLog.Mark($"acoustid: {(int)answer.StatusCode} for {Path.GetFileName(path)}: {reason}");
                LastError = reason;
                return found;
            }
            using JsonDocument doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            foreach (JsonElement result in doc.RootElement.Arr("results"))
            {
                double score = result.TryGetProperty("score", out JsonElement s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0;
                foreach (JsonElement recording in result.Arr("recordings"))
                {
                    string title = recording.Str("title") ?? "";
                    string artist = recording.Arr("artists").Select(a => a.Str("name") ?? "").FirstOrDefault(n => n.Length > 0) ?? "";
                    JsonElement group = recording.Arr("releasegroups").FirstOrDefault();
                    string album = group.ValueKind == JsonValueKind.Object ? group.Str("title") ?? "" : "";
                    string groupId = group.ValueKind == JsonValueKind.Object ? group.Str("id") ?? "" : "";
                    if (title.Length == 0 && album.Length == 0) continue;
                    found.Add(new Match(title, artist, album, recording.Str("id") ?? "", groupId, score));
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("acoustid: " + ex.Message);
        }
        return found.OrderByDescending(m => m.Score).ThenBy(m => m.Album.Length == 0).Take(8).ToList();
    }
}
