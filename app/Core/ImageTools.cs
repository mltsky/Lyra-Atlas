using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <param name="Luminance">Brilho médio da capa, de 0 (escura) a 1 (clara). Usado no escurecimento adaptativo.</param>
/// <param name="Accent">Cor de destaque derivada da capa, já clareada para ter contraste em fundo escuro.</param>
/// <param name="Palette">Três cores dominantes, da mais frequente para a menos frequente.</param>
public sealed record ImageStats(double Luminance, Color Accent, Color[] Palette);

/// <summary>A capa em miniatura (pixels BGRA), guardada para refazer o desfoque quando a intensidade muda.</summary>
public sealed record BlurSource(byte[] Bgra, int Width, int Height);

public static class ImageTools
{
    /// <summary>Reduz a imagem (se passar de maxWidth) antes de guardar os pixels: fan arts grandes não precisam de 1280 px para desfocar.</summary>
    public static BlurSource ToBlurSource(BitmapSource image, int maxWidth)
    {
        if (image.PixelWidth <= maxWidth) return ToBlurSource(image);
        double scale = (double)maxWidth / image.PixelWidth;
        return ToBlurSource(new TransformedBitmap(image, new ScaleTransform(scale, scale)));
    }

    public static BlurSource ToBlurSource(BitmapSource image)
    {
        FormatConvertedBitmap converted = new(image, PixelFormats.Bgra32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight, stride = w * 4;
        byte[] pixels = new byte[h * stride];
        converted.CopyPixels(pixels, stride, 0);
        return new BlurSource(pixels, w, h);
    }

    /// <summary>
    /// Desfoca na CPU, uma única vez, numa imagem pequena. Mostrar um bitmap já desfocado custa quase nada,
    /// ao contrário de um BlurEffect de tela cheia, que a placa de vídeo recalcula sempre que algo atrás muda.
    /// strength usa a mesma escala de antes (0 a 120, em pixels de uma tela de 1280 de largura).
    /// </summary>
    public static BitmapSource Blur(BlurSource source, double strength)
    {
        int w = source.Width, h = source.Height;
        byte[] data = (byte[])source.Bgra.Clone();

        double radius = strength * w / 1280.0;      // raio equivalente nesta imagem pequena
        if (radius >= 0.5)
        {
            int box = Math.Max(1, (int)Math.Round(radius * 0.28));
            byte[] temp = new byte[data.Length];
            for (int pass = 0; pass < 3; pass++)     // três "box blurs" aproximam um desfoque gaussiano
            {
                BoxBlurHorizontal(data, temp, w, h, box);
                BoxBlurVertical(temp, data, w, h, box);
            }
        }

        BitmapSource result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, data, w * 4);
        result.Freeze();
        return result;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = 2 * r + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int c = 0; c < 4; c++)
            {
                int sum = 0;
                for (int i = -r; i <= r; i++) sum += src[row + Math.Clamp(i, 0, w - 1) * 4 + c];

                for (int x = 0; x < w; x++)
                {
                    dst[row + x * 4 + c] = (byte)(sum / window);
                    sum += src[row + Math.Min(w - 1, x + r + 1) * 4 + c] - src[row + Math.Max(0, x - r) * 4 + c];
                }
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = 2 * r + 1;
        int stride = w * 4;
        for (int x = 0; x < w; x++)
        {
            for (int c = 0; c < 4; c++)
            {
                int column = x * 4 + c;
                int sum = 0;
                for (int i = -r; i <= r; i++) sum += src[Math.Clamp(i, 0, h - 1) * stride + column];

                for (int y = 0; y < h; y++)
                {
                    dst[y * stride + column] = (byte)(sum / window);
                    sum += src[Math.Min(h - 1, y + r + 1) * stride + column] - src[Math.Max(0, y - r) * stride + column];
                }
            }
        }
    }

    /// <summary>A picture of our own (a poster...): the quick way, or (refused or failed: an odd header, CMYK...) the safe one.</summary>
    /// <summary>A picture's size in pixels, read from its header (0×0 if it can't be read).</summary>
    public static (int Width, int Height) SizeOf(byte[] bytes)
    {
        try
        {
            using MemoryStream ms = new(bytes);
            BitmapDecoder d = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            return d.Frames.Count > 0 ? (d.Frames[0].PixelWidth, d.Frames[0].PixelHeight) : (0, 0);
        }
        catch
        {
            return (0, 0);
        }
    }

    public static BitmapImage DecodeAny(byte[] bytes, int pixelWidth)
    {
        try { return Decode(bytes, pixelWidth); }
        catch { return DecodeUntrusted(bytes, pixelWidth); }
    }

    public static BitmapImage Decode(byte[] bytes, int pixelWidth)
    {
        // Cabeçalho estranho (enorme, 12 bits, CMYK): recusa com uma exceção comum em vez de arriscar o decodificador nativo
        if (!ImageGuard.IsSafe(bytes, out string unsafeReason)) throw new NotSupportedException(unsafeReason);

        BitmapImage image = new();
        using MemoryStream stream = new(bytes);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;   // perfis ICC defeituosos davam erro (e o gerenciador de cores é código nativo)
        image.DecodePixelWidth = pixelWidth;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>
    /// Decodifica uma imagem DE FORA (foto de artista baixada, do cache ou do MusicBee). Os bytes originais NUNCA chegam ao decodificador
    /// nativo do Windows: um decodificador gerenciado lê e reduz a imagem (um arquivo defeituoso vira uma exceção comum) e o WPF só carrega o
    /// PNG limpo que sai daí.
    /// </summary>
    public static BitmapImage DecodeUntrusted(byte[] bytes, int pixelWidth)
    {
        byte[] clean = SafeDecoder.ToCleanPng(bytes, pixelWidth);

        BitmapImage image = new();
        using MemoryStream stream = new(clean);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static ImageStats Analyze(BitmapSource source)
    {
        double scale = 32.0 / Math.Max(source.PixelWidth, source.PixelHeight);
        BitmapSource small = scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
        FormatConvertedBitmap converted = new(small, PixelFormats.Bgra32, null, 0);

        int w = converted.PixelWidth, h = converted.PixelHeight, stride = w * 4;
        byte[] px = new byte[h * stride];
        converted.CopyPixels(px, stride, 0);

        List<(double r, double g, double b)> samples = new(w * h);
        double lum = 0;
        for (int i = 0; i + 3 < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2];
            samples.Add((r, g, b));
            lum += (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
        }
        lum /= Math.Max(1, samples.Count);

        List<(double r, double g, double b, int n)> clusters = KMeans(samples, 3);
        List<Color> palette = clusters.Select(c => Color.FromRgb((byte)c.r, (byte)c.g, (byte)c.b)).ToList();
        while (palette.Count < 3) palette.Add(palette.Count > 0 ? palette[^1] : Color.FromRgb(90, 90, 90));

        // The highlight: the most vivid hue the picture really has, counted by pixels (not the 3 average colors, which blur a
        // small red detail on a black cover into dark brown, and tint a grey picture with its noise). A picture with no real
        // color (black and white, even slightly tinted) gets a neutral light highlight.
        double[] hueWeight = new double[24], hueCount = new double[24], hr = new double[24], hg = new double[24], hb = new double[24];
        // (counted on a bigger copy than the 32 pixels above: a thin red title on a black cover is lost when shrunk that far)
        double bigScale = 96.0 / Math.Max(source.PixelWidth, source.PixelHeight);
        BitmapSource big = bigScale < 1 ? new TransformedBitmap(source, new ScaleTransform(bigScale, bigScale)) : source;
        FormatConvertedBitmap bigPx = new(big, PixelFormats.Bgra32, null, 0);
        int bw = bigPx.PixelWidth, bh = bigPx.PixelHeight, bstride = bw * 4;
        byte[] bpx = new byte[bh * bstride];
        bigPx.CopyPixels(bpx, bstride, 0);
        List<(double r, double g, double b)> colorSamples = new(bw * bh);
        for (int i = 0; i + 3 < bpx.Length; i += 4) colorSamples.Add((bpx[i + 2], bpx[i + 1], bpx[i]));
        foreach ((double r, double g, double b) in colorSamples)
        {
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double chroma = max - min;
            if (chroma < 40 || max < 50 || chroma / max < 0.28) continue;   // (grey, near black, washed out: not a color)
            double hue;
            if (max == r) hue = ((g - b) / chroma + 6) % 6;
            else if (max == g) hue = (b - r) / chroma + 2;
            else hue = (r - g) / chroma + 4;
            int bucket = Math.Clamp((int)(hue / 6 * 24), 0, 23);
            double weight = chroma / 255.0 * (0.4 + chroma / max);
            hueWeight[bucket] += weight; hueCount[bucket]++;
            hr[bucket] += r * weight; hg[bucket] += g * weight; hb[bucket] += b * weight;
        }
        int bestBucket = -1;
        double bestScore = 0;
        for (int i = 0; i < 24; i++)
        {
            // (a bucket and its neighbours are one color; it needs a quarter of a percent of the picture: a speck of noise isn't a color)
            double near = hueCount[i] + hueCount[(i + 1) % 24] + hueCount[(i + 23) % 24];
            if (near < Math.Max(6, colorSamples.Count * 0.0025)) continue;
            double score = hueWeight[i] + 0.5 * (hueWeight[(i + 1) % 24] + hueWeight[(i + 23) % 24]);
            if (score > bestScore) { bestScore = score; bestBucket = i; }
        }
        Color accent = bestBucket < 0
            ? Color.FromRgb(235, 235, 235)
            : EnsureLight(Color.FromRgb((byte)(hr[bestBucket] / hueWeight[bestBucket]), (byte)(hg[bestBucket] / hueWeight[bestBucket]), (byte)(hb[bestBucket] / hueWeight[bestBucket])));

        return new ImageStats(lum, accent, palette.ToArray());
    }

    private static List<(double r, double g, double b, int n)> KMeans(List<(double r, double g, double b)> samples, int k)
    {
        if (samples.Count == 0) return new() { (128, 128, 128, 1) };

        var sorted = samples.OrderBy(p => p.r * 0.3 + p.g * 0.59 + p.b * 0.11).ToList();
        var centroids = new (double r, double g, double b)[k];
        for (int i = 0; i < k; i++)
            centroids[i] = sorted[(int)((i + 0.5) / k * (sorted.Count - 1))];

        int[] counts = new int[k];
        for (int iteration = 0; iteration < 8; iteration++)
        {
            var sums = new (double r, double g, double b)[k];
            counts = new int[k];

            foreach (var p in samples)
            {
                int best = 0;
                double bestDistance = double.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    double dr = p.r - centroids[c].r, dg = p.g - centroids[c].g, db = p.b - centroids[c].b;
                    double d = dr * dr + dg * dg + db * db;
                    if (d < bestDistance) { bestDistance = d; best = c; }
                }
                sums[best].r += p.r;
                sums[best].g += p.g;
                sums[best].b += p.b;
                counts[best]++;
            }

            for (int c = 0; c < k; c++)
                if (counts[c] > 0) centroids[c] = (sums[c].r / counts[c], sums[c].g / counts[c], sums[c].b / counts[c]);
        }

        return Enumerable.Range(0, k)
            .Where(i => counts[i] > 0)
            .Select(i => (centroids[i].r, centroids[i].g, centroids[i].b, counts[i]))
            .OrderByDescending(x => x.Item4)
            .ToList();
    }

    private static (double s, double v) SaturationValue(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;
        double min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
        return (max <= 0 ? 0 : (max - min) / max, max);
    }

    private static Color EnsureLight(Color c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B));
        const double target = 190;
        if (max <= 0 || max >= target) return c;
        double f = target / max;
        return Color.FromRgb((byte)Math.Min(255, c.R * f), (byte)Math.Min(255, c.G * f), (byte)Math.Min(255, c.B * f));
    }

    public static Color Darken(Color c, double factor)
    {
        factor = Math.Clamp(factor, 0, 1);
        return Color.FromRgb((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));
    }
}
