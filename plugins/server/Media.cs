using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LibVLCSharp.Shared;

namespace LyraServer;

/// <summary>
/// The files served: pictures (made the size asked for, kept), lyrics (a .lrc beside the song, or its tags), songs as
/// they are (with ranges: seeking) or converted with Lyra's VLC to Opus or MP3 at the bit rate asked for — a converted
/// song is kept (up to the size chosen), sent while it's being made, and served whole the next time.
/// </summary>
public sealed partial class MediaFiles
{
    private readonly Server server;
    private LibVLC? vlc;
    private readonly object vlcGate = new();
    private readonly ConcurrentDictionary<string, Task<bool>> jobs = new();
    private readonly SemaphoreSlim converting = new(2);

    public MediaFiles(Server server) => this.server = server;

    private string CacheDir(string name)
    {
        string dir = Path.Combine(server.Settings.DataDir, "cache", name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Configure()
    {
        _ = Task.Run(() => TrimCache(CacheDir("transcoded"), (long)server.Settings.TranscodeCacheMb * 1024 * 1024));
        _ = Task.Run(() => TrimCache(CacheDir("pictures"), 300L * 1024 * 1024));
    }

    // ---------------------------------------------------------------- pictures

    /// <summary>The size to send a picture at: what the app asks for, at most the "Album pictures" setting
    /// (0: the original file, as it is). UPnP players never ask: they get the setting's size.</summary>
    public int CoverSize(int asked, bool dlna = false)
    {
        int max = server.Settings.CoverMax;
        if (asked <= 0 || dlna) return max;
        return max == 0 ? asked : Math.Min(asked, max);
    }

    /// <summary>A picture's type, from its first bytes (an original sent as it is may be a PNG).</summary>
    public static string PictureType(byte[] b) =>
        b.Length > 4 && b[0] == 0x89 && b[1] == 0x50 ? "image/png"
        : b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[8] == 0x57 ? "image/webp"
        : b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D ? "image/bmp"
        : "image/jpeg";

    /// <summary>A picture made at most <paramref name="size"/> pixels wide and high, as a JPEG, kept; 0: the original
    /// file's bytes as they are (full resolution, not encoded again).</summary>
    // (GDI+ made two pictures at a time at most: a phone opening a page of 300 posters asked for them all at once,
    // and the server ended with an access violation; the same picture is made once, not by two requests together)
    // (and still crashed with two: now one at a time — a resized picture is kept, so each is made once)
    private readonly SemaphoreSlim drawing = new(1);
    private readonly ConcurrentDictionary<string, object> making = new();

    public byte[]? Picture(string key, Func<byte[]?> original, int size)
    {
        if (size <= 0) return original();
        size = Math.Clamp(size, 32, 6000);
        lock (making.GetOrAdd(key + "|" + size, _ => new object()))
        {
            drawing.Wait();
            try { return MakePicture(key, original, size); }
            finally { drawing.Release(); }
        }
    }

    private byte[]? MakePicture(string key, Func<byte[]?> original, int size)
    {
        size = Math.Clamp(size, 32, 6000);
        string file = Path.Combine(CacheDir("pictures"), Hash(key + "|" + size) + ".jpg");
        try
        {
            if (File.Exists(file)) return File.ReadAllBytes(file);
        }
        catch { /* made again */ }
        byte[]? bytes = original();
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using MemoryStream input = new(bytes);
            using Image image = Image.FromStream(input);
            if (Math.Max(image.Width, image.Height) <= size && bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return bytes;   // (already a JPEG that small: as it is)
            double scale = Math.Min(1, (double)size / Math.Max(image.Width, image.Height));
            int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
            using Bitmap result = new(w, h);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, 0, 0, w, h);
            }
            using MemoryStream output = new();
            ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using EncoderParameters quality = new(1);
            quality.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
            result.Save(output, jpeg, quality);
            byte[] made = output.ToArray();
            try
            {
                string temp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
                File.WriteAllBytes(temp, made);
                File.Move(temp, file, overwrite: true);
            }
            catch { /* kept next time */ }
            return made;
        }
        catch (Exception ex)
        {
            Log.Write($"picture {key}: {ex.Message}");
            return bytes;   // (not a picture it can read: as it is)
        }
    }

    /// <summary>An album's picture: beside its songs, or inside its first song.</summary>
    public byte[]? AlbumPicture(Album album)
    {
        try
        {
            if (album.Cover.Length > 0 && File.Exists(album.Cover)) return File.ReadAllBytes(album.Cover);
            foreach (Song s in album.Songs.Take(3))
                if (EmbeddedPicture(s.Url) is { } inside) return inside;
        }
        catch { /* none */ }
        return null;
    }

    public static byte[]? EmbeddedPicture(string path)
    {
        try
        {
            using TagLib.File tags = TagLib.File.Create(path, TagLib.ReadStyle.Average);
            TagLib.IPicture? best = tags.Tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? tags.Tag.Pictures.FirstOrDefault();
            return best?.Data?.Data;
        }
        catch
        {
            return null;
        }
    }

    public static byte[]? FileBytes(string path)
    {
        try { return path.Length > 0 && File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch { return null; }
    }

    // ---------------------------------------------------------------- lyrics

    public sealed record LyricLine(long StartMs, string Text);

    /// <summary>The song's lyrics: a .lrc beside it (synced), or its tags; null when it has none.</summary>
    public static (bool Synced, List<LyricLine> Lines, string Plain)? Lyrics(Song s)
    {
        string text = "";
        try
        {
            string lrc = Path.ChangeExtension(s.Url, ".lrc");
            if (File.Exists(lrc)) text = File.ReadAllText(lrc);
            else
            {
                using TagLib.File tags = TagLib.File.Create(s.Url, TagLib.ReadStyle.Average);
                text = tags.Tag.Lyrics ?? "";
                if (text.Length == 0 && File.Exists(Path.ChangeExtension(s.Url, ".txt"))) text = File.ReadAllText(Path.ChangeExtension(s.Url, ".txt"));
            }
        }
        catch { /* none */ }
        if (text.Trim().Length == 0) return null;
        List<LyricLine> lines = new();
        bool synced = false;
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            MatchCollection stamps = Stamp().Matches(raw);
            if (stamps.Count > 0)
            {
                string words = Stamp().Replace(raw, "").Trim();
                words = WordStamp().Replace(words, "").Trim();   // (word-by-word stamps: the line's text)
                foreach (Match m in stamps)
                {
                    long ms = long.Parse(m.Groups[1].Value) * 60000 + (long)(double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * 1000);
                    lines.Add(new LyricLine(ms, words));
                    synced = true;
                }
            }
            else if (!MetaLine().IsMatch(raw)) lines.Add(new LyricLine(0, raw.Trim()));
        }
        if (synced) lines = lines.Where(l => l.StartMs > 0 || l.Text.Length > 0).OrderBy(l => l.StartMs).ToList();
        string plain = string.Join("\n", lines.Select(l => l.Text));
        return (synced, lines, plain);
    }

    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordStamp();

    [GeneratedRegex(@"^\s*\[[a-zA-Z]+:.*\]\s*$")]
    private static partial Regex MetaLine();

    // ---------------------------------------------------------------- songs

    public static string ContentType(string suffix) => suffix.ToLowerInvariant() switch
    {
        "mp3" => "audio/mpeg",
        "flac" => "audio/flac",
        "m4a" or "aac" or "alac" => "audio/mp4",
        "ogg" or "oga" => "audio/ogg",
        "opus" => "audio/ogg",
        "wav" => "audio/wav",
        "wma" => "audio/x-ms-wma",
        "aif" or "aiff" => "audio/aiff",
        "ape" => "audio/x-ape",
        "wv" => "audio/x-wavpack",
        "dsf" or "dff" => "audio/x-dsd",
        "mp4" or "m4v" => "video/mp4",
        "mkv" => "video/x-matroska",
        "webm" => "video/webm",
        "avi" => "video/x-msvideo",
        "mov" => "video/quicktime",
        "ts" or "m2ts" => "video/mp2t",
        "wmv" => "video/x-ms-wmv",
        _ => "application/octet-stream",
    };

    /// <summary>Whether a song is sent as it is: no format asked for (or "raw"), and no bit rate it's over.</summary>
    public bool AsItIs(Song s, string format, int maxBitRate, out string target, out int kbps)
    {
        format = format.Trim().ToLowerInvariant();
        target = format is "mp3" ? "mp3" : format is "opus" or "ogg" ? "opus" : server.Settings.TranscodeFormat;
        int own = server.Music.DetailsOf(s)?.BitRate ?? 0;
        bool lossless = s.Suffix is "flac" or "wav" or "aif" or "aiff" or "ape" or "wv" or "alac" or "dsf" or "dff";
        kbps = maxBitRate > 0 ? Math.Clamp(maxBitRate, 32, 320) : 192;
        if (format == "raw") return true;
        if (format is "mp3" or "opus" or "ogg") return format == s.Suffix && (maxBitRate <= 0 || (own > 0 && own <= maxBitRate));
        if (maxBitRate <= 0) return true;
        return !lossless && own > 0 && own <= maxBitRate;
    }

    /// <summary>Sends a converted song: the kept copy, or one being made (sent as it grows).</summary>
    public async Task SendConvertedAsync(HttpContext context, Song s, string target, int kbps)
    {
        FileInfo info = new(s.Url);
        string key = Hash($"{s.Url}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{target}|{kbps}");
        string ext = target == "mp3" ? "mp3" : "opus";
        string dir = CacheDir("transcoded");
        string done = Path.Combine(dir, key + "." + ext), part = done + ".part";
        string type = target == "mp3" ? "audio/mpeg" : "audio/ogg";
        if (File.Exists(done))
        {
            File.SetLastAccessTimeUtc(done, DateTime.UtcNow);
            await Results.File(done, type, enableRangeProcessing: true).ExecuteAsync(context);
            return;
        }
        Task<bool> job = jobs.GetOrAdd(key, _ => Task.Run(() => ConvertAsync(s.Url, part, done, target, kbps)));
        context.Response.ContentType = type;
        context.Response.Headers["X-Content-Duration"] = (server.Music.DetailsOf(s)?.Seconds ?? 0).ToString();
        // the copy as it's made: what's there, then what comes, until the conversion ends
        long sent = 0;
        byte[] buffer = new byte[64 * 1024];
        DateTime started = DateTime.UtcNow;
        while (!context.RequestAborted.IsCancellationRequested)
        {
            string current = File.Exists(done) ? done : part;
            if (File.Exists(current))
            {
                await using FileStream read = new(current, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                read.Seek(sent, SeekOrigin.Begin);
                int n;
                while ((n = await read.ReadAsync(buffer, context.RequestAborted)) > 0)
                {
                    await context.Response.Body.WriteAsync(buffer.AsMemory(0, n), context.RequestAborted);
                    sent += n;
                }
            }
            if (job.IsCompleted && (File.Exists(done) ? new FileInfo(done).Length : File.Exists(part) ? new FileInfo(part).Length : 0) <= sent) break;
            if (!job.IsCompleted && sent == 0 && DateTime.UtcNow - started > TimeSpan.FromSeconds(30)) break;   // (nothing came)
            await Task.Delay(150, context.RequestAborted);
        }
    }

    private async Task<bool> ConvertAsync(string source, string part, string done, string target, int kbps)
    {
        await converting.WaitAsync();
        try
        {
            if (File.Exists(done)) return true;
            File.Delete(part);
            LibVLC? libvlc = Vlc();
            if (libvlc == null) return false;
            string codec = target == "mp3" ? "acodec=mp3" : "acodec=opus,samplerate=48000";
            string mux = target == "mp3" ? "raw" : "ogg";
            TaskCompletionSource<bool> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using LibVLCSharp.Shared.Media media = new(libvlc, new Uri(source));
            media.AddOption($":sout=#transcode{{vcodec=none,{codec},ab={kbps},channels=2}}:std{{access=file,mux={mux},dst='{part}'}}");
            media.AddOption(":sout-keep");
            media.AddOption(":no-sout-video");
            media.AddOption(":no-video");
            using MediaPlayer player = new(media);
            player.EndReached += (_, _) => finished.TrySetResult(true);
            player.EncounteredError += (_, _) => finished.TrySetResult(false);
            player.Play();
            Task first = await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromMinutes(20)));
            bool ok = first == finished.Task && finished.Task.Result;
            await Task.Run(player.Stop);
            if (ok && File.Exists(part) && new FileInfo(part).Length > 1000)
            {
                File.Move(part, done, overwrite: true);
                return true;
            }
            Log.Write($"conversion failed: {Path.GetFileName(source)} → {target} {kbps}");
            return false;
        }
        catch (Exception ex)
        {
            Log.Write("conversion: " + ex.Message);
            return false;
        }
        finally
        {
            converting.Release();
            _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ => jobs.TryRemove(Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(part)), out Task<bool>? _));
        }
    }

    private bool coreReady;

    /// <summary>VLC's files, from Lyra's own folder (once).</summary>
    private void EnsureCore()
    {
        if (coreReady) return;
        if (server.Settings.VlcDir.Length > 0 && Directory.Exists(server.Settings.VlcDir)) Core.Initialize(server.Settings.VlcDir);
        else Core.Initialize();
        coreReady = true;
    }

    /// <summary>VLC, from Lyra's own folder (made the first time a song is converted).</summary>
    private LibVLC? Vlc()
    {
        lock (vlcGate)
        {
            if (vlc != null) return vlc;
            try
            {
                EnsureCore();
                vlc = new LibVLC("--no-video", "--quiet", "--no-stats", "--aout=adummy");
                Log.Write("VLC ready for converting (" + server.Settings.VlcDir + ")");
            }
            catch (Exception ex)
            {
                Log.Write("VLC: " + ex.Message);
            }
            return vlc;
        }
    }

    // ---------------------------------------------------------------- videos converted for phones

    private LibVLC? videoVlc;
    private readonly SemaphoreSlim liveVideos = new(2);
    private readonly SemaphoreSlim videoTurn = new(1);
    private readonly ConcurrentDictionary<string, long> durations = new();

    /// <summary>VLC for videos (the songs' one has no video at all).</summary>
    private LibVLC? VideoVlc()
    {
        lock (vlcGate)
        {
            if (videoVlc != null) return videoVlc;
            try
            {
                EnsureCore();
                videoVlc = new LibVLC("--quiet", "--no-stats", "--aout=adummy", "--vout=dummy", "--no-osd");
            }
            catch (Exception ex)
            {
                Log.Write("VLC (video): " + ex.Message);
            }
            return videoVlc;
        }
    }

    /// <summary>A video file's length in ms (read once), or 0.</summary>
    public async Task<long> DurationAsync(string file)
    {
        if (durations.TryGetValue(file, out long had)) return had;
        try
        {
            // read by TagLib (MP4, MKV, AVI…), not by VLC: VLC's parser running beside a conversion crashed the server
            long ms = await Task.Run(() =>
            {
                using TagLib.File tf = TagLib.File.Create(file);
                return (long)tf.Properties.Duration.TotalMilliseconds;
            });
            if (ms > 0) durations[file] = ms;
            return Math.Max(0, ms);
        }
        catch (Exception ex)
        {
            Log.Write($"duration {Path.GetFileName(file)}: {ex.Message}");
            return 0;
        }
    }

    /// <summary>
    /// A video converted while it's watched, for a phone that can't play it as it is (its video or sound): H.264 and AAC
    /// stereo in MPEG-TS, at most <paramref name="height"/> lines, from <paramref name="startSeconds"/> on (the phone asks
    /// again from where it seeks to). Written to a file that's sent as it grows; stopped and deleted when the phone goes.
    /// </summary>
    public async Task SendLiveVideoAsync(HttpContext context, string source, double startSeconds, int height, int audioTrack)
    {
        LibVLC? libvlc = VideoVlc();
        if (libvlc == null)
        {
            context.Response.StatusCode = 503;
            return;
        }
        if (!await liveVideos.WaitAsync(TimeSpan.FromSeconds(5), context.RequestAborted))
        {
            context.Response.StatusCode = 429;   // (two converting already)
            return;
        }
        string dir = CacheDir("live");
        foreach (FileInfo old in new DirectoryInfo(dir).EnumerateFiles())
            if (DateTime.UtcNow - old.LastWriteTimeUtc > TimeSpan.FromMinutes(10)) try { old.Delete(); } catch { /* in use */ }
        string file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".ts");
        // (one conversion starts or stops at a time: VLC's encoders crashed — 0xC0000005 — when a seek stopped one while
        // the next one started)
        await videoTurn.WaitAsync();
        videoTurn.Release();
        Log.Write($"video: converting {Path.GetFileName(source)} from {startSeconds:0}s ({height}p)");
        (int kbps, int lines) = height >= 1080 ? (6000, 1080) : height >= 720 ? (3500, 720) : (1500, 480);
        MediaPlayer? player = null;
        LibVLCSharp.Shared.Media? media = null;
        bool ended = false;
        server.StreamChanged(1, "Lyra (converted)");
        try
        {
            media = new LibVLCSharp.Shared.Media(libvlc, new Uri(source));
            media.AddOption($":sout=#transcode{{vcodec=h264,venc=x264{{preset=veryfast,profile=high,level=41}},vb={kbps},maxheight={lines},"
                + $"acodec=mp4a,ab=192,channels=2,samplerate=48000}}:std{{access=file,mux=ts,dst='{file}'}}");
            media.AddOption(":sout-keep");
            media.AddOption(":no-sout-spu");
            if (startSeconds > 0) media.AddOption(":start-time=" + startSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            if (audioTrack >= 0) media.AddOption(":audio-track=" + audioTrack);
            await videoTurn.WaitAsync();
            try
            {
                player = new MediaPlayer(media);
                player.EndReached += (_, _) => ended = true;
                player.EncounteredError += (_, _) => ended = true;
                player.Play();
            }
            finally
            {
                videoTurn.Release();
            }
            context.Response.ContentType = "video/mp2t";
            context.Response.Headers.CacheControl = "no-store";
            long sent = 0;
            byte[] buffer = new byte[128 * 1024];
            DateTime started = DateTime.UtcNow;
            while (!context.RequestAborted.IsCancellationRequested)
            {
                if (File.Exists(file))
                {
                    await using FileStream read = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    read.Seek(sent, SeekOrigin.Begin);
                    int n;
                    while ((n = await read.ReadAsync(buffer, context.RequestAborted)) > 0)
                    {
                        await context.Response.Body.WriteAsync(buffer.AsMemory(0, n), context.RequestAborted);
                        sent += n;
                    }
                }
                if (ended && (!File.Exists(file) || new FileInfo(file).Length <= sent)) break;
                if (sent == 0 && DateTime.UtcNow - started > TimeSpan.FromSeconds(40)) break;   // (nothing came)
                await Task.Delay(120, context.RequestAborted);
            }
        }
        catch (OperationCanceledException) { /* the phone went (or seeks: it asks again) */ }
        catch (Exception ex)
        {
            Log.Write($"video conversion {Path.GetFileName(source)}: {ex.Message}");
        }
        finally
        {
            server.StreamChanged(-1, "");
            MediaPlayer? stopping = player;
            LibVLCSharp.Shared.Media? done = media;
            _ = Task.Run(async () =>
            {
                await videoTurn.WaitAsync();
                try
                {
                    try { stopping?.Stop(); } catch { /* stopped */ }
                    stopping?.Dispose();
                    done?.Dispose();
                }
                finally
                {
                    videoTurn.Release();
                }
                try { File.Delete(file); } catch { /* next time */ }
                Log.Write("video: conversion stopped");
                liveVideos.Release();
            });
        }
    }

    /// <summary>Subtitle files beside a video (Name.srt, Name.en.srt, Name.forced.pt.vtt...), for the phone to add.</summary>
    public static List<string> SubtitlesBeside(string video)
    {
        try
        {
            string dir = Path.GetDirectoryName(video) ?? "", name = Path.GetFileNameWithoutExtension(video);
            return Directory.EnumerateFiles(dir, name + "*")
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".srt" or ".vtt" or ".ass" or ".ssa")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    /// <summary>Removes the oldest kept files above the size allowed.</summary>
    private static void TrimCache(string dir, long limit)
    {
        try
        {
            List<FileInfo> files = new DirectoryInfo(dir).EnumerateFiles().OrderBy(f => f.LastAccessTimeUtc).ToList();
            long total = files.Sum(f => f.Length);
            foreach (FileInfo f in files)
            {
                if (total <= limit) break;
                if (f.Name.EndsWith(".part") && DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromHours(1)) continue;
                total -= f.Length;
                f.Delete();
            }
        }
        catch { /* next time */ }
    }

    public static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
