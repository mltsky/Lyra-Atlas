using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>
/// Gera um mosaico com capas de álbuns da biblioteca (sorteadas a cada vez), usado como fundo do menu principal.
/// Tem de ser chamado na thread de UI (desenha com WPF); as capas vêm do cache e são esperadas por no máximo alguns segundos.
/// </summary>
public static class CollageBuilder
{
    public static async Task<BitmapSource?> BuildAsync(IReadOnlyList<AlbumInfo> albums, CoverCache covers,
        int columns = 8, int rows = 5, int tile = 200)
    {
        List<AlbumInfo> candidates = albums.Where(a => a.CoverUrl.Length > 0).ToList();
        if (candidates.Count == 0) return null;

        Random random = new();
        int wanted = columns * rows;
        List<AlbumInfo> picked = candidates.OrderBy(_ => random.Next()).Take(wanted).ToList();

        // Se há poucos álbuns, repete até preencher
        while (picked.Count < wanted) picked.Add(candidates[random.Next(candidates.Count)]);

        BitmapSource?[] images = new BitmapSource?[wanted];
        TaskCompletionSource allDone = new();
        int remaining = wanted;
        for (int i = 0; i < wanted; i++)
        {
            int index = i;
            covers.Request(picked[i].CoverUrl, bitmap =>
            {
                images[index] = bitmap;
                if (Interlocked.Decrement(ref remaining) == 0) allDone.TrySetResult();
            });
        }
        await Task.WhenAny(allDone.Task, Task.Delay(8000));   // capas que não chegaram a tempo ficam como quadrados escuros

        int width = columns * tile, height = rows * tile;
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            Brush placeholder = new SolidColorBrush(Color.FromRgb(28, 28, 34));
            for (int i = 0; i < wanted; i++)
            {
                Rect cell = new((i % columns) * tile, (i / columns) * tile, tile, tile);
                if (images[i] is BitmapSource bitmap) dc.DrawImage(bitmap, cell);
                else dc.DrawRectangle(placeholder, null, cell);
            }
        }

        RenderTargetBitmap target = new(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();

        // Guarda uma cópia (útil como papel de parede e para conferir o resultado)
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            JpegBitmapEncoder encoder = new() { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(target));
            using FileStream file = File.Create(Path.Combine(AppConfig.DataDir, "collage.jpg"));
            encoder.Save(file);
        }
        catch
        {
            // não é essencial
        }
        return target;
    }
}
