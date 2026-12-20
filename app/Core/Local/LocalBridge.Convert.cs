using System.Text.Json;
using LibVLCSharp.Shared;

namespace HtpcPlayer.Core.Local;

// Songs converted to another format (MP3, AAC, Ogg, Opus, FLAC, WAV): into a folder of their own, or in place of the originals
// (the library then keeps their play counts and playlists under the new files).
public sealed partial class LocalBridge
{
    private bool converting;

    private void StartConvert(JsonElement m)
    {
        List<string> sources = Strings(m, "urls").Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ConvertFormat? format = AudioConverter.Find(m.Str("format"));
        int kbps = (int)m.Num("kbps");
        bool replace = m.Str("mode") == "replace";
        string folder = m.Str("folder") ?? "";
        if (format == null || sources.Count == 0 || (!replace && !Directory.Exists(folder)))
        {
            Notice("convert.nothing");
            return;
        }
        if (converting)
        {
            Notice("convert.busy");
            return;
        }
        converting = true;
        Notice("convert.started", sources.Count, format.Label);
        _ = Task.Run(async () =>
        {
            int good = 0, failed = 0;
            List<(string From, string To)> moved = new();
            try
            {
                using LibVLC vlc = new("--quiet", "--no-video", "--no-osd");
                foreach (string source in sources)
                {
                    string temp = Path.Combine(Path.GetTempPath(), "lyra-convert-" + Guid.NewGuid().ToString("N") + "." + format.Ext);
                    try
                    {
                        if (!await AudioConverter.ConvertAsync(vlc, source, temp, format, kbps, CancellationToken.None).ConfigureAwait(false))
                        {
                            failed++;
                            CrashLog.Mark("convert: failed: " + source);
                            continue;
                        }
                        AudioConverter.CopyTags(source, temp);
                        string name = Path.GetFileNameWithoutExtension(source);
                        string target = Path.Combine(replace ? Path.GetDirectoryName(source)! : folder, name + "." + format.Ext);
                        if (!replace)
                        {
                            for (int n = 2; File.Exists(target); n++) target = Path.Combine(folder, name + " (" + n + ")." + format.Ext);
                            File.Move(temp, target);
                        }
                        else
                        {
                            bool samePlace = string.Equals(source, target, StringComparison.OrdinalIgnoreCase);
                            if (!samePlace) AudioConverter.Discard(source);
                            File.Move(temp, target, overwrite: true);
                            moved.Add((source, target));
                        }
                        good++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        CrashLog.Mark("convert: " + source + ": " + ex.Message);
                    }
                    finally
                    {
                        try { if (File.Exists(temp)) File.Delete(temp); } catch { /* left in the temp folder */ }
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("convert", ex);
            }
            Post(() =>
            {
                foreach ((string from, string to) in moved)
                    if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) store.Move(from, to);
                converting = false;
                if (moved.Count > 0)
                {
                    store.MarkDirty();
                    pages = null;
                    EmitEvent("library_changed");
                    StartScan(false);   // (the new files read again: format, bitrate, size)
                }
                Notice(failed > 0 ? "convert.done_failed" : "convert.done", good, failed);
            });
        });
    }
}
