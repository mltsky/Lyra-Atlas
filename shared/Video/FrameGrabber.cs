using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace HtpcVideo;

/// <summary>
/// Takes one picture out of a video, without showing anything: VLC decodes it silently into memory (no window, no sound)
/// from a point in the video, and the frame is saved as a .jpg. Used for "a frame of the video as its cover" and for the
/// automatic thumbnail of videos without a cover.
/// </summary>
public static class FrameGrabber
{
    private const int MaxWidth = 1280;

    /// <summary>A video is playing: the automatic pictures wait (VLC is left alone for the player).</summary>
    public static volatile bool PlayerOpen;

    /// <summary>
    /// Saves a frame of <paramref name="part"/> to <paramref name="file"/> (jpg). <paramref name="atMs"/>: where (null = a fifth
    /// of the way in, past the opening titles). Waits a few frames after the jump so the picture has settled (no grey smear).
    /// </summary>
    public static async Task<bool> GrabAsync(VideoPart part, string file, long? atMs = null, int timeoutMs = 20_000)
    {
        LibVLC? lib = VideoEngine.Lib;
        if (lib == null) return false;
        return await Task.Run(async () =>
        {
            Media? media = null;
            MediaPlayer? player = null;
            Grab grab = new();
            try
            {
                media = VideoEngine.CreateMedia(part, menus: false);
                media.AddOption(":no-audio");
                media.AddOption(":no-sub-autodetect-file");
                long at = atMs ?? 0;
                if (atMs == null)
                {
                    // the length first (local files parse quickly), to start a fifth of the way in
                    try
                    {
                        await media.Parse(MediaParseOptions.ParseLocal, 5000);
                        if (media.Duration > 0) at = Math.Min(media.Duration / 5, 15 * 60_000);
                    }
                    catch { /* no length: from 1 min */ }
                    if (at <= 0) at = 60_000;
                }
                media.AddOption(":start-time=" + (at / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture));

                // no Mute here: in VLC muting is shared by the whole app (it would mute the video that is playing). The media has
                // no audio at all (":no-audio"), so nothing is heard anyway.
                player = new MediaPlayer(media) { EnableHardwareDecoding = false };
                player.SetVideoFormatCallbacks(grab.Format, grab.Cleanup);
                player.SetVideoCallbacks(grab.Lock, null, grab.Display);
                player.EncounteredError += (_, _) => grab.Done.TrySetResult(false);
                player.EndReached += (_, _) => grab.Done.TrySetResult(grab.Copy != null);
                player.Play();

                Task finished = await Task.WhenAny(grab.Done.Task, Task.Delay(timeoutMs));
                if (grab.Copy == null) return false;
                // the real shape, from the video's information (its pixel shape)
                try
                {
                    foreach (MediaTrack t in media.Tracks)
                    {
                        if (t.TrackType != TrackType.Video || t.Data.Video.Width == 0 || t.Data.Video.Height == 0) continue;
                        VideoTrack v = t.Data.Video;
                        double sar = v.SarNum > 0 && v.SarDen > 0 ? (double)v.SarNum / v.SarDen : 1;
                        if (v.SarNum > 0 || grab.Aspect <= 0) grab.Aspect = v.Width * sar / v.Height;
                        break;
                    }
                }
                catch { /* the pixels' shape */ }
                return Save(grab, file);
            }
            catch (Exception ex)
            {
                VideoEngine.Mark("frame: " + ex.Message);
                return false;
            }
            finally
            {
                try { player?.Stop(); } catch { }
                player?.Dispose();
                media?.Dispose();
                grab.Free();
            }
        });
    }

    /// <summary>Saves a picture that's already on screen (the player's current frame).</summary>
    public static bool Save(BitmapSource picture, string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            JpegBitmapEncoder encoder = new() { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using FileStream stream = File.Create(file);
            encoder.Save(stream);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool Save(Grab grab, string file)
    {
        if (grab.Copy == null || grab.Width == 0) return false;
        BitmapSource bitmap = BitmapSource.Create((int)grab.Width, (int)grab.Height, 96, 96, PixelFormats.Bgr32, null, grab.Copy, (int)grab.Pitch);
        // DVDs and anamorphic videos have wide (or narrow) pixels: the picture is stretched to its real shape
        if (grab.Aspect > 0 && Math.Abs(grab.Aspect - (double)grab.Width / grab.Height) > 0.02)
        {
            double sx = grab.Aspect * grab.Height / grab.Width;
            bitmap = new TransformedBitmap(bitmap, new ScaleTransform(sx, 1));
        }
        bitmap.Freeze();
        return Save(bitmap, file);
    }

    /// <summary>VLC's callbacks: one buffer, copied once the picture has settled.</summary>
    private sealed class Grab
    {
        public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public uint Width, Height, Pitch;
        public double Aspect;
        public byte[]? Copy;
        private IntPtr buffer;
        private int frames;

        public uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            Marshal.Copy(Encoding.ASCII.GetBytes("RV32"), 0, chroma, 4);
            if (width == 0 || height == 0) return 0;
            Aspect = IsDvdSize(width, height) ? 0 : (double)width / height;
            if (width > MaxWidth)
            {
                double scale = (double)MaxWidth / width;
                width = (uint)Math.Max(2, Math.Round(width * scale / 2) * 2);
                height = (uint)Math.Max(2, Math.Round(height * scale / 2) * 2);
            }
            pitches = width * 4;
            lines = height;
            Width = width;
            Height = height;
            Pitch = pitches;
            Free();
            buffer = Marshal.AllocHGlobal((int)(pitches * lines));
            return 1;
        }

        public void Cleanup(ref IntPtr opaque) { }

        public IntPtr Lock(IntPtr opaque, IntPtr planes)
        {
            Marshal.WriteIntPtr(planes, buffer);
            return IntPtr.Zero;
        }

        public void Display(IntPtr opaque, IntPtr picture)
        {
            // the first pictures after a jump can be half-built: the 8th is taken
            if (++frames < 8 || Copy != null || buffer == IntPtr.Zero) return;
            byte[] copy = new byte[Pitch * Height];
            Marshal.Copy(buffer, copy, 0, copy.Length);
            Copy = copy;
            Done.TrySetResult(true);
        }

        public void Free()
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
        }

        private static bool IsDvdSize(uint w, uint h) => (w is 720 or 704) && (h is 480 or 576);
    }
}
