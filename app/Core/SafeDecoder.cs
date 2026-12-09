using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>
/// Pictures from outside (artist photos, downloaded covers) read, made smaller and saved again, with Windows' own codecs
/// (WIC, through WPF). ImageSharp did this before, but from 3.2 / 4.0 it needs a paid or registered license key to build,
/// so it was dropped.
///
/// The crashes WIC had were in its shrink-while-decoding path (DecodePixelWidth) and in its color management: here a
/// picture is decoded whole, its color profile ignored, and only then scaled; a header that is too large is refused
/// before WIC sees it. A damaged file becomes an ordinary exception.
/// </summary>
public static class SafeDecoder
{
    private const long MaxPixels = 36_000_000;   // ~6000 x 6000, as ImageGuard

    /// <summary>The first frame, decoded whole (no color profile), frozen; any format Windows reads (JPEG, PNG, GIF, BMP,
    /// TIFF, WebP and HEIC with their Store extensions...).</summary>
    private static BitmapSource Load(byte[] bytes, out BitmapDecoder decoder)
    {
        if (ImageGuard.TrySize(bytes, out int w0, out int h0) && (long)w0 * h0 > MaxPixels)
            throw new InvalidDataException($"picture too large ({w0}x{h0})");
        using MemoryStream stream = new(bytes, writable: false);
        decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("no picture");
        BitmapSource frame = decoder.Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > MaxPixels) throw new InvalidDataException($"picture too large ({frame.PixelWidth}x{frame.PixelHeight})");
        // (8 bits a channel, with alpha: the same for every format from here on)
        BitmapSource plain = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        plain.Freeze();
        return plain;
    }

    private static BitmapSource Load(byte[] bytes) => Load(bytes, out _);

    /// <summary>The picture at width × height (only ever smaller).</summary>
    private static BitmapSource Scale(BitmapSource source, int width, int height)
    {
        if (width >= source.PixelWidth && height >= source.PixelHeight) return source;
        TransformedBitmap scaled = new(source, new ScaleTransform(width / (double)source.PixelWidth, height / (double)source.PixelHeight));
        // (copied into memory: the scaled pixels computed once, here, off the screen's thread)
        WriteableBitmap copy = new(scaled);
        copy.Freeze();
        return copy;
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource source)
    {
        encoder.Frames.Add(BitmapFrame.Create(source));
        using MemoryStream output = new();
        encoder.Save(output);
        return output.ToArray();
    }

    private static byte[] Jpeg(BitmapSource source, int quality)
    {
        FormatConvertedBitmap rgb = new(source, PixelFormats.Bgr24, null, 0);
        return Encode(new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) }, rgb);
    }

    private static byte[] Png(BitmapSource source) => Encode(new PngBitmapEncoder(), source);

    private static bool HasAlpha(BitmapSource bgra)
    {
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        byte[] row = new byte[stride];
        for (int y = 0; y < h; y += 4)
        {
            bgra.CopyPixels(new System.Windows.Int32Rect(0, y, w, 1), row, stride, 0);
            for (int x = 3; x < stride; x += 16)
                if (row[x] < 250) return true;
        }
        return false;
    }

    /// <summary>Any picture made a clean PNG (8 bits, no profiles) at most <paramref name="maxWidth"/> px wide.</summary>
    public static byte[] ToCleanPng(byte[] bytes, int maxWidth)
    {
        BitmapSource image = Load(bytes);
        // a damaged header often gives a 1-pixel strip or a picture with no proportion: refused
        if (image.PixelWidth < 8 || image.PixelHeight < 8 || image.PixelWidth > 16 * image.PixelHeight || image.PixelHeight > 16 * image.PixelWidth)
            throw new InvalidDataException($"picture of an odd size ({image.PixelWidth}x{image.PixelHeight})");
        if (maxWidth > 0 && image.PixelWidth > maxWidth)
            image = Scale(image, maxWidth, Math.Max(1, (int)Math.Round(image.PixelHeight * (double)maxWidth / image.PixelWidth)));
        return Png(image);
    }

    /// <summary>
    /// A downloaded picture made ready to keep on disk: JPEG and PNG stay as they are; WebP, GIF, BMP, TIFF... become a
    /// JPEG (a PNG when they have transparency). Null when it is not a picture at all (an error page, a damaged file).
    /// </summary>
    public static (byte[] Bytes, string Extension)? ForDisk(byte[] bytes)
    {
        try
        {
            BitmapSource image = Load(bytes);
            if (image.PixelWidth < 8 || image.PixelHeight < 8) return null;
            if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8) return (bytes, ".jpg");
            if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return (bytes, ".png");
            bool alpha = HasAlpha(image);
            return alpha ? (Png(image), ".png") : (Jpeg(image, 92), ".jpg");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A picture made small: a JPEG at most <paramref name="maxSide"/> px on its longer side. Null: not a picture.</summary>
    public static byte[]? ToSmallJpeg(byte[] bytes, int maxSide, int quality = 85)
    {
        try
        {
            BitmapSource image = Load(bytes);
            if (image.PixelWidth < 8 || image.PixelHeight < 8) return null;
            int longer = Math.Max(image.PixelWidth, image.PixelHeight);
            if (maxSide > 0 && longer > maxSide)
            {
                double scale = (double)maxSide / longer;
                image = Scale(image, Math.Max(1, (int)Math.Round(image.PixelWidth * scale)), Math.Max(1, (int)Math.Round(image.PixelHeight * scale)));
            }
            return Jpeg(image, quality);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A JPEG no bigger than <paramref name="size"/> on its longest side (throws when it is not a picture).</summary>
    public static byte[] ResizeToJpeg(byte[] bytes, int size, int quality = 88)
    {
        BitmapSource image = Load(bytes);
        int longer = Math.Max(image.PixelWidth, image.PixelHeight);
        if (longer > size)
        {
            double scale = (double)size / longer;
            image = Scale(image, Math.Max(1, (int)Math.Round(image.PixelWidth * scale)), Math.Max(1, (int)Math.Round(image.PixelHeight * scale)));
        }
        return Jpeg(image, quality);
    }

    /// <summary>Width and height from the file's header (nothing decoded), or null when it is not a picture.</summary>
    public static (int Width, int Height)? Measure(byte[] bytes)
    {
        try
        {
            if (ImageGuard.TrySize(bytes, out int w, out int h)) return (w, h);
            using MemoryStream stream = new(bytes, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return decoder.Frames.Count > 0 ? (decoder.Frames[0].PixelWidth, decoder.Frames[0].PixelHeight) : null;
        }
        catch
        {
            return null;
        }
    }
}
