using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>One page of a booklet: a picture, or a page of a PDF.</summary>
public sealed record BookletPage(string Path, int PdfPage = -1)
{
    public bool IsPdf => PdfPage >= 0;
}

/// <summary>
/// An album's booklet: the pictures in its booklet folder ("booklet", "scans", "encarte", "livret", "artwork"... in the
/// album's folder, or one level deeper) in their natural order (2 before 10), and the PDFs in the album's folder or there,
/// each page a page. Also the album's other pictures (alternative covers): those outside the booklet's folders, big
/// enough to be real pictures (no thumbnails or players' cache files), each picture once.
/// </summary>
public static class Booklets
{
    private static readonly string[] PictureExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff" };
    private static readonly string[] BookletWords = { "booklet", "scan", "encarte", "livret", "artwork", "inlay", "libreto", "folheto" };
    private static readonly Regex Digits = new(@"\d+", RegexOptions.Compiled);

    public static string? FolderOf(AlbumInfo album)
    {
        try { return album.Tracks.Count > 0 ? Path.GetDirectoryName(album.Tracks[0].Url) : null; }
        catch { return null; }
    }

    public static bool IsBookletFolder(string dir)
    {
        string name = Path.GetFileName(dir.TrimEnd('\\')).ToLowerInvariant();
        return BookletWords.Any(name.Contains);
    }

    private static bool IsPicture(string f) => PictureExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase);

    /// <summary>Not a real picture of the album: hidden or system files (Windows Media Player's AlbumArt_..., Thumbs.db's).</summary>
    private static bool IsJunk(string f)
    {
        try
        {
            FileAttributes a = File.GetAttributes(f);
            if ((a & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
        }
        catch { return true; }
        string name = Path.GetFileNameWithoutExtension(f);
        return name.StartsWith("AlbumArt", StringComparison.OrdinalIgnoreCase) || name.StartsWith("._", StringComparison.Ordinal)
            || name.Equals("thumb", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_small", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Names in their natural order: "page 2" before "page 10".</summary>
    public static int Natural(string a, string b) =>
        string.Compare(Digits.Replace(a, m => m.Value.PadLeft(8, '0')), Digits.Replace(b, m => m.Value.PadLeft(8, '0')), StringComparison.OrdinalIgnoreCase);

    /// <summary>The booklet's pictures and PDFs (a PDF's pages come once it's opened). Empty: no booklet.</summary>
    public static List<string> Files(AlbumInfo album)
    {
        List<string> files = new();
        string? dir = FolderOf(album);
        if (dir == null || !Directory.Exists(dir)) return files;
        try
        {
            files.AddRange(Directory.EnumerateFiles(dir, "*.pdf").Where(f => !IsJunk(f)).OrderBy(f => f, Comparer<string>.Create(Natural)));
            foreach (string sub in Directory.EnumerateDirectories(dir).Where(IsBookletFolder).OrderBy(f => f, Comparer<string>.Create(Natural)))
            {
                IEnumerable<string> inside = Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories)
                    .Where(f => (IsPicture(f) || f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) && !IsJunk(f));
                files.AddRange(inside.OrderBy(f => f, Comparer<string>.Create(Natural)));
            }
        }
        catch
        {
            // a folder that can't be read
        }
        return files;
    }

    // whether a folder has a booklet, for a minute (an album opened again doesn't read its folder again)
    private static readonly Dictionary<string, (bool Has, long At)> HasCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A folder's booklet was just saved (or removed): asked again next time, not from the minute's memory.</summary>
    public static void Forget(string folder)
    {
        lock (HasCache) HasCache.Remove(folder.TrimEnd('\\', '/'));
        lock (HasCache) HasCache.Remove(folder);
    }

    /// <summary>
    /// The album's booklet deleted (to the Recycle Bin): its booklet folders and the PDFs beside the songs. Null: done;
    /// else what failed.
    /// </summary>
    public static string? Delete(AlbumInfo album)
    {
        string? dir = FolderOf(album);
        if (dir == null || !Directory.Exists(dir)) return null;
        try
        {
            foreach (string pdf in Directory.EnumerateFiles(dir, "*.pdf").ToList())
                if (!Recycle(pdf)) throw new IOException(Path.GetFileName(pdf));
            foreach (string sub in Directory.EnumerateDirectories(dir).Where(IsBookletFolder).ToList())
                if (!Recycle(sub)) throw new IOException(Path.GetFileName(sub));
            Forget(dir);
            return null;
        }
        catch (Exception ex)
        {
            Forget(dir);
            return ex.Message;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int Aborted;
        public IntPtr Mappings;
        public string? Title;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOp op);

    /// <summary>A file or folder to the Recycle Bin (no questions).</summary>
    private static bool Recycle(string path)
    {
        ShFileOp op = new() { Func = 3, From = path + "\0\0", Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 };
        return SHFileOperation(ref op) == 0 && op.Aborted == 0;
    }

    public static bool Has(AlbumInfo album)
    {
        string? dir = FolderOf(album);
        if (dir == null) return false;
        long now = Environment.TickCount64;
        lock (HasCache)
            if (HasCache.TryGetValue(dir, out var known) && now - known.At < 60_000) return known.Has;
        bool has = Files(album).Count > 0;
        lock (HasCache)
        {
            if (HasCache.Count > 2000) HasCache.Clear();
            HasCache[dir] = (has, now);
        }
        return has;
    }

    /// <summary>
    /// The album's other pictures (slow: reads them; call it off the screen's thread): outside the booklet's folders, at
    /// least 300 pixels both ways, each picture once (the same content under two names counts once).
    /// </summary>
    public static List<string> OtherPictures(AlbumInfo album)
    {
        List<string> found = new();
        string? dir = FolderOf(album);
        if (dir == null || !Directory.Exists(dir)) return found;
        HashSet<string> seen = new();
        try
        {
            IEnumerable<string> candidates = Directory.EnumerateFiles(dir).Where(IsPicture).OrderBy(f => f, Comparer<string>.Create(Natural))
                .Concat(Directory.EnumerateDirectories(dir).Where(d => !IsBookletFolder(d))
                    .SelectMany(d => Directory.EnumerateFiles(d).Where(IsPicture).OrderBy(f => f, Comparer<string>.Create(Natural))));
            foreach (string f in candidates)
            {
                if (found.Count >= 24) break;
                // (a soundtrack's own art — the game's, the film's, the franchise's, downloaded beside its songs — isn't a cover)
                string name = Path.GetFileName(f);
                if (name.StartsWith("soundtrack-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("franchise-", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("fanart", StringComparison.OrdinalIgnoreCase) || name.StartsWith("backdrop", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsJunk(f) || !BigEnough(f)) continue;
                string hash;
                using (FileStream s = File.OpenRead(f)) hash = Convert.ToHexString(MD5.HashData(s));
                if (seen.Add(hash)) found.Add(f);
            }
        }
        catch
        {
            // a folder that can't be read
        }
        return found;
    }

    private static bool BigEnough(string file)
    {
        try
        {
            // (the header only, read by hand: a JPEG's or PNG's size; another format counts as big enough)
            using FileStream s = File.OpenRead(file);
            byte[] head = new byte[(int)Math.Min(s.Length, 256 * 1024)];
            int read = s.Read(head, 0, head.Length);
            if (!ImageGuard.TrySize(head.AsSpan(0, read).ToArray(), out int w, out int h)) return s.Length > 30_000;
            return w >= 300 && h >= 300;
        }
        catch
        {
            return false;
        }
    }

    // ================================================================ reading the pages

    /// <summary>The pages: each picture, each PDF's pages (opened to count them).</summary>
    public static async Task<List<BookletPage>> PagesAsync(IEnumerable<string> files)
    {
        List<BookletPage> pages = new();
        foreach (string f in files)
        {
            if (!f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                pages.Add(new BookletPage(f));
                continue;
            }
            try
            {
                Windows.Data.Pdf.PdfDocument doc = await OpenPdf(f);
                for (int i = 0; i < doc.PageCount; i++) pages.Add(new BookletPage(f, i));
            }
            catch (Exception ex)
            {
                CrashLog.Mark("booklet: can't open " + f + ": " + ex.Message);
            }
        }
        return pages;
    }

    private static readonly Dictionary<string, Windows.Data.Pdf.PdfDocument> OpenPdfs = new(StringComparer.OrdinalIgnoreCase);

    private static async Task<Windows.Data.Pdf.PdfDocument> OpenPdf(string path)
    {
        if (OpenPdfs.TryGetValue(path, out var known)) return known;
        Windows.Storage.StorageFile file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        Windows.Data.Pdf.PdfDocument doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        if (OpenPdfs.Count > 8) OpenPdfs.Clear();
        OpenPdfs[path] = doc;
        return doc;
    }

    /// <summary>A page as a picture, about this wide (a PDF's page drawn at that width).</summary>
    public static async Task<BitmapSource?> RenderAsync(BookletPage page, int width)
    {
        try
        {
            byte[] bytes;
            if (page.IsPdf)
            {
                Windows.Data.Pdf.PdfDocument doc = await OpenPdf(page.Path);
                using Windows.Data.Pdf.PdfPage p = doc.GetPage((uint)page.PdfPage);
                using Windows.Storage.Streams.InMemoryRandomAccessStream stream = new();
                await p.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(200, width) });
                stream.Seek(0);
                using Stream read = stream.AsStreamForRead();
                using MemoryStream copy = new();
                await read.CopyToAsync(copy);
                bytes = copy.ToArray();
            }
            else bytes = await File.ReadAllBytesAsync(page.Path);
            return await Task.Run(() =>
            {
                BitmapSource image;
                try { image = ImageTools.Decode(bytes, width); }
                catch { image = ImageTools.DecodeUntrusted(bytes, width); }   // (a scan too big or odd for the safe path: made clean first)
                if (!image.IsFrozen) image.Freeze();
                return image;
            });
        }
        catch (Exception ex)
        {
            CrashLog.Mark("booklet: can't draw a page of " + page.Path + ": " + ex.Message);
            return null;
        }
    }
}
