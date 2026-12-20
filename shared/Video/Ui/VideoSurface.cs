using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace HtpcVideo.Ui;

/// <summary>
/// Shows VLC's video inside the app's own window. VLC decodes each picture into memory (with the subtitles and DVD menu
/// highlights already drawn on it) and the picture is copied into a WPF bitmap. Nothing of VLC is ever a window of its own,
/// so the app's controls can always be drawn over the video and receive the mouse, the keyboard and the controller.
///
/// Three buffers take turns: VLC writes one, one waits with the newest picture, and the screen reads the third, so a
/// picture is never shown half-written and neither side waits for the other.
/// </summary>
public sealed class VideoSurface : Grid
{
    private const int LimitWidth = 1920, LimitHeight = 1088;   // bigger videos (4K) are scaled down by VLC: copying them would be too slow

    private readonly Image image = new() { Stretch = Stretch.Fill };
    private readonly Border frame = new();
    private readonly Viewbox box = new() { Stretch = Stretch.Uniform };

    // ---- shared with VLC's thread
    private readonly object sizeLock = new();
    private readonly IntPtr[] buffers = new IntPtr[3];
    private int bufferBytes;
    private int write, ready = 1, read = 2;
    private volatile bool fresh;
    private volatile int formatVersion;
    private uint videoWidth, videoHeight, pitch;

    // the callbacks must stay referenced while VLC can call them
    private readonly MediaPlayer.LibVLCVideoFormatCb formatCb;
    private readonly MediaPlayer.LibVLCVideoCleanupCb cleanupCb;
    private readonly MediaPlayer.LibVLCVideoLockCb lockCb;
    private readonly MediaPlayer.LibVLCVideoDisplayCb displayCb;

    // ---- interface thread
    private WriteableBitmap? bitmap;
    private int bitmapVersion = -1;
    private bool rendering;
    private double sourceAspect = 16.0 / 9;
    private double? forcedAspect;

    /// <summary>The video has a picture (the first picture arrived).</summary>
    public bool HasPicture { get; private set; }

    public event Action? FirstPicture;

    public VideoSurface()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        frame.Child = image;
        box.Child = frame;
        Children.Add(box);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        formatCb = OnFormat;
        cleanupCb = OnCleanup;
        lockCb = OnLock;
        displayCb = OnDisplay;
        Loaded += (_, _) => StartRendering();
        Unloaded += (_, _) => StopRendering();
    }

    /// <summary>Connects a player: its pictures come here. Call before Play.</summary>
    public void Attach(MediaPlayer player)
    {
        HasPicture = false;
        image.Source = null;
        player.SetVideoFormatCallbacks(formatCb, cleanupCb);
        player.SetVideoCallbacks(lockCb, null, displayCb);
        StartRendering();
    }

    /// <summary>The shape of the picture: null = the video's own (from its pixel shape), or a fixed one (16:9...).</summary>
    public void SetAspect(double? aspect)
    {
        forcedAspect = aspect;
        ApplyShape();
    }

    /// <summary>The video's own shape, e.g. 16:9 for an anamorphic DVD stored as 720×480.</summary>
    /// <param name="known">From the video's own information (its display shape). Only for plain video files
    /// (<see cref="LockShape"/>): from then on the pixels' shape no longer changes it. Discs (DVD folders, .iso, .ifo)
    /// work exactly as before.</param>
    public void SetSourceAspect(double aspect, bool known = false)
    {
        if (aspect <= 0.2 || aspect > 5) return;
        // the video's own display shape (with its pixels' shape, SAR) wins over the stored size: a 16:9 DVD is stored as
        // 720×480 (1.5), so the stored size must never replace it. Discs: a new title gives its own shape again (known).
        if (!known && sourceKnown) return;
        if (known) sourceKnown = true;
        sourceAspect = aspect;
        ApplyShape();
    }

    private bool sourceKnown;

    /// <summary>
    /// The picture's real size, straight from the player (a disc mid-play, when no format event is coming). Only the
    /// pixels' shape: a shape the video itself declares still wins over it.
    /// </summary>
    public void SetVideoSize(uint width, uint height)
    {
        if (width == 0 || height == 0 || sourceKnown) return;
        SetSourceAspect((double)width / height);
    }

    /// <summary>The shape known so far is forgotten (another video in the same player): the next one gives its own.</summary>
    public void ForgetShape()
    {
        sourceKnown = false;
        ApplyShape();
    }

    /// <summary>A plain video file is playing: its own shape, once known, is kept (no jump when the first frames arrive).
    /// Off for discs.</summary>
    public bool LockShape { get; set; }

    /// <summary>The video itself has said its shape (not just the shape of its pixels).</summary>
    public bool ShapeKnown => sourceKnown;

    /// <summary>The shape the picture is shown in now (the video's own, or the one chosen).</summary>
    public double ShownAspect => forcedAspect ?? sourceAspect;

    /// <summary>The shape changed (the mini player's video window follows it).</summary>
    public event Action? ShapeChanged;

    /// <summary>Fill = fill the screen, cutting the edges (instead of black bars).</summary>
    public bool Fill
    {
        get => box.Stretch == Stretch.UniformToFill;
        set => box.Stretch = value ? Stretch.UniformToFill : Stretch.Uniform;
    }

    private void ApplyShape()
    {
        double aspect = forcedAspect ?? sourceAspect;
        frame.Height = 1000;
        frame.Width = 1000 * aspect;
        // (in the trace: which shape the picture is being shown in, and where it came from)
        VideoEngine.Mark($"forma da imagem: {aspect:0.###} ({(forcedAspect != null ? "escolhida" : sourceKnown ? "do vídeo" : "dos pixels")}"
            + $", {videoWidth}x{videoHeight}, {(Fill ? "preenchendo" : "inteira")})");
        ShapeChanged?.Invoke();
    }

    // ================================================================ VLC's thread

    private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // BGRA, 4 bytes a pixel (VLC converts and, if needed, scales down)
        byte[] fourcc = Encoding.ASCII.GetBytes("RV32");
        Marshal.Copy(fourcc, 0, chroma, 4);
        if (width == 0 || height == 0) return 0;

        double aspectOfPixels = (double)width / height;
        if (width > LimitWidth || height > LimitHeight)
        {
            double scale = Math.Min((double)LimitWidth / width, (double)LimitHeight / height);
            width = (uint)Math.Max(2, Math.Round(width * scale / 2) * 2);
            height = (uint)Math.Max(2, Math.Round(height * scale / 2) * 2);
        }
        pitches = width * 4;
        lines = height;

        lock (sizeLock)
        {
            int bytes = checked((int)(pitches * lines));
            if (bytes != bufferBytes)
            {
                FreeBuffers();
                for (int i = 0; i < buffers.Length; i++) buffers[i] = Marshal.AllocHGlobal(bytes);
                bufferBytes = bytes;
                System.Threading.Interlocked.Add(ref liveBytes, (long)bytes * buffers.Length);
            }
            videoWidth = width;
            videoHeight = height;
            pitch = pitches;
            formatVersion++;
        }
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // until the real shape is known (see SetSourceAspect), the pixels' shape
            if (!sourceKnown) SetSourceAspect(aspectOfPixels);
        }));
        return 1;   // one picture buffer
    }

    private void OnCleanup(ref IntPtr opaque)
    {
        // the buffers are kept (and reused) until the surface is disposed: the screen may still be reading one
    }

    private IntPtr OnLock(IntPtr opaque, IntPtr planes)
    {
        IntPtr target = buffers[Volatile.Read(ref write)];
        Marshal.WriteIntPtr(planes, target);
        return IntPtr.Zero;
    }

    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        // the picture just written becomes the newest one; VLC writes the next into the one that was waiting
        int done = Volatile.Read(ref write);
        int previous = Interlocked.Exchange(ref ready, done);
        Volatile.Write(ref write, previous);
        fresh = true;
    }

    // ================================================================ interface thread

    private void StartRendering()
    {
        if (rendering) return;
        rendering = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!rendering) return;
        rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!fresh) return;
        fresh = false;
        lock (sizeLock)
        {
            if (bufferBytes == 0 || videoWidth == 0) return;
            if (bitmap == null || bitmapVersion != formatVersion || bitmap.PixelWidth != videoWidth || bitmap.PixelHeight != videoHeight)
            {
                bitmap = new WriteableBitmap((int)videoWidth, (int)videoHeight, 96, 96, PixelFormats.Bgr32, null);
                bitmapVersion = formatVersion;
                image.Source = bitmap;
            }
            read = Interlocked.Exchange(ref ready, read);
            try
            {
                bitmap.WritePixels(new Int32Rect(0, 0, (int)videoWidth, (int)videoHeight), buffers[read], bufferBytes, (int)pitch);
            }
            catch
            {
                return;
            }
        }
        if (!HasPicture)
        {
            HasPicture = true;
            FirstPicture?.Invoke();
        }
    }

    /// <summary>A copy of the picture on screen now, in its real shape (for "use this frame as the cover"). Null: none yet.</summary>
    public BitmapSource? Snapshot()
    {
        if (bitmap == null || !HasPicture) return null;
        BitmapSource copy = bitmap.Clone();
        double pixels = (double)copy.PixelWidth / copy.PixelHeight;
        double shape = ShownAspect;
        if (Math.Abs(shape - pixels) > 0.02) copy = new TransformedBitmap(copy, new ScaleTransform(shape / pixels, 1));
        copy.Freeze();
        return copy;
    }

    /// <summary>Shows black (between videos).</summary>
    public void Clear()
    {
        image.Source = null;
        bitmap = null;
        HasPicture = false;
        sourceAspect = 16.0 / 9;
        sourceKnown = false;
        forcedAspect = null;
        ApplyShape();
    }

    private static long liveBytes;

    /// <summary>The picture memory held by every surface now (for the trace).</summary>
    public static long LiveBytes => System.Threading.Interlocked.Read(ref liveBytes);

    private void FreeBuffers()
    {
        if (bufferBytes > 0) System.Threading.Interlocked.Add(ref liveBytes, -(long)bufferBytes * buffers.Count(b => b != IntPtr.Zero));
        for (int i = 0; i < buffers.Length; i++)
        {
            if (buffers[i] != IntPtr.Zero) Marshal.FreeHGlobal(buffers[i]);
            buffers[i] = IntPtr.Zero;
        }
        bufferBytes = 0;
    }

    /// <summary>Frees the picture memory (any thread). Only after the player that used this surface has stopped.</summary>
    public void ReleaseMemory()
    {
        lock (sizeLock) FreeBuffers();
    }
}
