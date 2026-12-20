using LibVLCSharp.Shared;

namespace HtpcPlayer.Core.Local;

/// <summary>A format songs can be converted to (VLC's own encoders do it: no other program is needed).</summary>
public sealed record ConvertFormat(string Key, string Label, string Ext, string Codec, string Mux, bool Lossy, int[] Rates, int DefaultRate);

public static class AudioConverter
{
    public static readonly ConvertFormat[] Formats =
    {
        new("mp3", "MP3", "mp3", "mp3", "raw", true, new[] { 128, 192, 256, 320 }, 256),
        new("aac", "AAC (M4A)", "m4a", "mp4a", "mp4", true, new[] { 128, 192, 256, 320 }, 256),
        new("ogg", "Ogg Vorbis", "ogg", "vorb", "ogg", true, new[] { 96, 128, 192, 256, 320 }, 192),
        new("opus", "Opus", "opus", "opus", "ogg", true, new[] { 64, 96, 128, 160, 192 }, 128),
        new("alac", "ALAC (M4A)", "m4a", "alac", "mp4", false, Array.Empty<int>(), 0),
        new("flac", "FLAC", "flac", "flac", "raw", false, Array.Empty<int>(), 0),
        new("wav", "WAV", "wav", "s16l", "wav", false, Array.Empty<int>(), 0),
    };

    public static ConvertFormat? Find(string? key) => Formats.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

    private static string Sout(ConvertFormat f, int kbps, string output)
    {
        string codec = "acodec=" + f.Codec;
        if (f.Lossy) codec += ",ab=" + (kbps > 0 ? kbps : f.DefaultRate);
        if (f.Key == "opus") codec += ",samplerate=48000";   // (Opus is 48 kHz)
        return "#transcode{" + codec + "}:std{access=file,mux=" + f.Mux + ",dst='" + output + "'}";
    }

    /// <summary>One song converted into <paramref name="output"/> (VLC plays it into the encoder, as "Convert / Save" does). False when it failed.</summary>
    public static async Task<bool> ConvertAsync(LibVLC vlc, string source, string output, ConvertFormat format, int kbps, CancellationToken token)
    {
        TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using Media media = new(vlc, source, FromType.FromPath);
        media.AddOption(":sout=" + Sout(format, kbps, output));
        media.AddOption(":sout-keep");
        using MediaPlayer player = new(vlc);
        player.EndReached += (_, _) => done.TrySetResult(true);
        player.EncounteredError += (_, _) => done.TrySetResult(false);
        player.Play(media);
        bool ok;
        using (token.Register(() => done.TrySetResult(false)))
        {
            Task finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromMinutes(30))).ConfigureAwait(false);
            ok = finished == done.Task && done.Task.Result;
        }
        // (stopped away from VLC's own thread; the file is closed by then)
        await Task.Run(() => { try { player.Stop(); } catch { /* stopping */ } }).ConfigureAwait(false);
        await Task.Delay(250).ConfigureAwait(false);
        return ok && File.Exists(output) && new FileInfo(output).Length > 0;
    }

    /// <summary>The song's tags, picture and Lyra's own fields written into the converted file (what the encoder did not carry over).</summary>
    public static void CopyTags(string source, string output)
    {
        try
        {
            StoredTrack read = TagIO.Read(source);
            Dictionary<string, string> tags = TagIO.ReadForEditor(read);
            Dictionary<string, string> changes = new();
            foreach ((string key, string value) in tags)
                if (value.Length > 0 && key is not ("rating" or "love") && (Array.IndexOf(TagIO.TagKeys, key) >= 0 || Array.IndexOf(TagIO.CustomKeys, key) >= 0
                    || Array.IndexOf(TagIO.MusicBrainzKeys, key) >= 0 || key == "lyrics"))
                    changes[key] = value;
            TagIO.Write(output, changes, TagIO.ReadPicture(source));
        }
        catch
        {
            // (a format that keeps no tags: WAV)
        }
    }

    /// <summary>The file to the Recycle Bin (deleted if that is not possible).</summary>
    public static void Discard(string path)
    {
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch
        {
            File.Delete(path);
        }
    }
}
