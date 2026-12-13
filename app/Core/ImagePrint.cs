using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>
/// A picture's fingerprint (a difference hash of its 9×8 grey thumbnail): the same photo from two sources — resized,
/// recompressed, a little cropped — gets nearly the same one, so duplicates can be left out (the bigger one kept).
/// </summary>
public static class ImagePrint
{
    /// <summary>The fingerprint, or null when the picture can't be read.</summary>
    public static ulong? Of(byte[] bytes)
    {
        try
        {
            BitmapImage small = new();
            small.BeginInit();
            small.CacheOption = BitmapCacheOption.OnLoad;
            small.StreamSource = new MemoryStream(bytes);
            small.DecodePixelWidth = 36;
            small.EndInit();
            small.Freeze();
            return Of(small);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The fingerprint of a picture already read.</summary>
    public static ulong? Of(BitmapSource picture)
    {
        try
        {
            BitmapSource source = picture;
            if (source.PixelWidth > 64)
            {
                double s = 36.0 / source.PixelWidth;
                source = new TransformedBitmap(source, new ScaleTransform(s, s));
            }
            FormatConvertedBitmap grey = new(source, PixelFormats.Gray8, null, 0);
            int w = grey.PixelWidth, h = grey.PixelHeight;
            if (w < 9 || h < 8) return null;
            byte[] pixels = new byte[w * h];
            grey.CopyPixels(pixels, w, 0);
            // 9×8 cells, each the average of its block
            double[,] cell = new double[9, 8];
            for (int cy = 0; cy < 8; cy++)
                for (int cx = 0; cx < 9; cx++)
                {
                    int x0 = cx * w / 9, x1 = Math.Max(x0 + 1, (cx + 1) * w / 9);
                    int y0 = cy * h / 8, y1 = Math.Max(y0 + 1, (cy + 1) * h / 8);
                    double sum = 0;
                    int n = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++) { sum += pixels[y * w + x]; n++; }
                    cell[cx, cy] = n > 0 ? sum / n : 0;
                }
            ulong hash = 0;
            int bit = 0;
            for (int cy = 0; cy < 8; cy++)
                for (int cx = 0; cx < 8; cx++, bit++)
                    if (cell[cx, cy] > cell[cx + 1, cy]) hash |= 1UL << bit;
            return hash;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Two fingerprints of the same picture (at most a few bits apart).</summary>
    public static bool Same(ulong a, ulong b) => BitOperations.PopCount(a ^ b) <= 6;

    /// <summary>The pictures without repeats: of near-identical ones, the biggest (by its bytes) stays, in the first one's place.</summary>
    public static List<T> Distinct<T>(IReadOnlyList<T> items, Func<T, byte[]> bytesOf)
    {
        List<(T Item, ulong? Print, long Size)> kept = new();
        foreach (T item in items)
        {
            byte[] bytes = bytesOf(item);
            ulong? print = Of(bytes);
            int same = print is ulong p ? kept.FindIndex(k => k.Print is ulong q && Same(p, q)) : -1;
            if (same < 0) kept.Add((item, print, bytes.LongLength));
            else if (bytes.LongLength > kept[same].Size) kept[same] = (item, print, bytes.LongLength);
        }
        return kept.Select(k => k.Item).ToList();
    }
}
