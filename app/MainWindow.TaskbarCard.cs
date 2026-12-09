using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// The taskbar's preview as a card (Settings › General › Taskbar preview): the playing song's cover, title, artist and album
// in place of the window's picture, with the previous / play / next buttons under it as before. Windows asks for the card
// when the preview opens (WM_DWMSENDICONICTHUMBNAIL) and for a picture of the window for "peek"; a new song or a pause
// makes it ask again.
public partial class MainWindow
{
    private const int WM_DWMSENDICONICTHUMBNAIL = 0x0323, WM_DWMSENDICONICLIVEPREVIEWBITMAP = 0x0326;
    private const int DWMWA_FORCE_ICONIC_REPRESENTATION = 7, DWMWA_HAS_ICONIC_BITMAP = 10;

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr hbmp, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr hbmp, IntPtr ptClient, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int colors;
    }

    private readonly List<Window> cardWindows = new();

    /// <summary>A window's taskbar preview becomes the card (or the window's own picture again, with the setting off).</summary>
    private void UseTaskbarCard(Window window)
    {
        void Hook()
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            if (!cardWindows.Contains(window))
            {
                cardWindows.Add(window);
                HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if (!CardOn) return IntPtr.Zero;
                    if (msg == WM_DWMSENDICONICTHUMBNAIL)
                    {
                        long l = lParam.ToInt64();
                        SendCard(h, (int)((l >> 16) & 0xFFFF), (int)(l & 0xFFFF));
                        handled = true;
                    }
                    else if (msg == WM_DWMSENDICONICLIVEPREVIEWBITMAP)
                    {
                        SendPeek(h, window);
                        handled = true;
                    }
                    return IntPtr.Zero;
                });
            }
            int on = CardOn ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_FORCE_ICONIC_REPRESENTATION, ref on, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_HAS_ICONIC_BITMAP, ref on, sizeof(int));
            WatchVideoForCard();
        }
        try
        {
            if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Hook();
            else window.SourceInitialized += (_, _) => { try { Hook(); } catch (Exception ex) { CrashLog.Mark("taskbar card: " + ex.Message); } };
        }
        catch (Exception ex)
        {
            CrashLog.Mark("taskbar card: " + ex.Message);
        }
    }

    /// <summary>A music video in front (YouTube or a file in the video window): the taskbar and Alt+Tab show the window
    /// itself — the moving picture. A film or a DVD gets its own card: its picture now, with its title, chapter and time.</summary>
    private bool VideoOnScreen => videoOpen && !videoBehind;

    private bool CardOn => config.TaskbarCard && !VideoOnScreen;

    /// <summary>The card shows the film or DVD playing (in front or behind), not the song.</summary>
    private bool CardShowsVideo => moviePlayer?.IsOpen == true && moviePlayer.CurrentItem != null;

    private System.Windows.Threading.DispatcherTimer? cardVideoWatch;
    private bool cardWasOn = true;

    /// <summary>Every 2 seconds: a video came on screen or went, the windows' previews switch between the card and themselves.</summary>
    private void WatchVideoForCard()
    {
        if (cardVideoWatch != null) return;
        cardVideoWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        cardVideoWatch.Tick += (_, _) =>
        {
            bool on = CardOn;
            if (on != cardWasOn)
            {
                cardWasOn = on;
                RefreshTaskbarCard();
                return;
            }
            RefreshTaskbarButtons();   // (a film's play / pause and its disc's menu, which the music's messages don't tell)
            // (while something plays, the card is drawn again when Windows next shows it: the time moves, a film's picture too.
            // Windows asks only while the preview or Alt+Tab is open — nothing is drawn otherwise.)
            if (on && (CardShowsVideo || state.IsPlaying)) InvalidateCards();
        };
        cardVideoWatch.Start();
    }

    /// <summary>The card changed (a new song, its cover, play / pause, the setting): Windows asks for it again.</summary>
    private void RefreshTaskbarCard()
    {
        foreach (Window w in cardWindows)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) continue;
                int on = CardOn ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_FORCE_ICONIC_REPRESENTATION, ref on, sizeof(int));
                DwmSetWindowAttribute(hwnd, DWMWA_HAS_ICONIC_BITMAP, ref on, sizeof(int));
                if (on == 1) DwmInvalidateIconicBitmaps(hwnd);
            }
            catch { /* the window is closing */ }
        }
    }

    private void InvalidateCards()
    {
        foreach (Window w in cardWindows)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd != IntPtr.Zero) DwmInvalidateIconicBitmaps(hwnd);
            }
            catch { /* closing */ }
        }
    }

    private void SendCard(IntPtr hwnd, int maxWidth, int maxHeight)
    {
        try
        {
            if (maxWidth <= 0 || maxHeight <= 0) return;
            // (a wide card: the cover at the left, the names at the right)
            int width = maxWidth, height = Math.Min(maxHeight, (int)(maxWidth * (CardShowsVideo ? 0.5625 : 0.53)));
            BitmapSource card = CardShowsVideo ? DrawVideoCard(width, height) : DrawCard(width, height);
            SetBitmap(card, bmp => DwmSetIconicThumbnail(hwnd, bmp, 0));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("taskbar card: " + ex.Message);
        }
    }

    private void SendPeek(IntPtr hwnd, Window window)
    {
        try
        {
            if (window.Content is not FrameworkElement content || content.ActualWidth < 1) return;
            DpiScale dpi = VisualTreeHelper.GetDpi(window);
            RenderTargetBitmap shot = new((int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            shot.Render(content);
            SetBitmap(shot, bmp => DwmSetIconicLivePreviewBitmap(hwnd, bmp, IntPtr.Zero, 0));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("taskbar peek: " + ex.Message);
        }
    }

    private static readonly FontFamily CardFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily CardTitleFont = new("Segoe UI Variable Display, Segoe UI");

    private static string CardTime(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private static TextBlock CardText(string text, double size, Brush brush, bool bold = false, FontFamily? font = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        FontFamily = font ?? CardFont, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>The thin progress bar with the elapsed and total time under it (and a DVD's chapter marks).</summary>
    private static FrameworkElement CardProgress(double position, double length, double unit, Brush fill, Brush labels, int chapterCount = 0)
    {
        double fraction = length > 0 ? Math.Clamp(position / length, 0, 1) : 0;
        Grid bar = new() { Height = Math.Max(3, unit * 0.32) };
        bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
        Grid fillPart = new();
        fillPart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
        fillPart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
        fillPart.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(2) });
        bar.Children.Add(fillPart);
        if (chapterCount > 1)
        {
            // (the chapters marked evenly — their real times aren't known here: a thin line between each)
            System.Windows.Controls.Primitives.UniformGrid ticks = new() { Columns = chapterCount, Margin = new Thickness(0, -1, 0, -1) };
            Brush tick = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255));
            for (int i = 0; i < chapterCount; i++)
                ticks.Children.Add(new Border { BorderBrush = tick, BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0) });
            bar.Children.Add(ticks);
        }
        DockPanel times = new() { Margin = new Thickness(0, unit * 0.35, 0, 0), LastChildFill = false };
        TextBlock left = CardText(CardTime(position), unit * 0.85, labels);
        TextBlock right = CardText(length > 0 ? CardTime(length) : "", unit * 0.85, labels);
        DockPanel.SetDock(right, Dock.Right);
        times.Children.Add(left);
        times.Children.Add(right);
        StackPanel both = new();
        both.Children.Add(bar);
        both.Children.Add(times);
        return both;
    }

    /// <summary>The song's card: on its cover's colors (the cover blurred and darkened behind), the cover at the left; at
    /// the right whether it plays, the title, the artist, the album and year, and the progress with its times.</summary>
    private BitmapSource DrawCard(int width, int height)
    {
        TrackInfo? t = state.Track;
        double pad = Math.Max(6, height * 0.075);
        double side = height - 2 * pad;
        double unit = Math.Clamp(height * 0.055, 8, 16);   // the small text's size
        Grid root = new() { Width = width, Height = height, ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x12, 0x14)) };
        ImageSource? coverImage = Cover.Source;
        if (coverImage != null)
            root.Children.Add(new Border
            {
                Margin = new Thickness(-height * 0.3), Background = new ImageBrush(coverImage) { Stretch = Stretch.UniformToFill },
                Effect = new System.Windows.Media.Effects.BlurEffect { Radius = Math.Max(12, height * 0.18), RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
            });
        Color tint = Color.FromRgb((byte)(accent.R * 0.25), (byte)(accent.G * 0.25), (byte)(accent.B * 0.25));
        root.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0xC8, 0x0E, 0x0C, 0x10), Color.FromArgb(0x90, tint.R, tint.G, tint.B), 0) });

        root.Children.Add(new Border
        {
            Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(pad), CornerRadius = new CornerRadius(side * 0.05),
            Background = coverImage != null ? new ImageBrush(coverImage) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = pad * 1.4, ShadowDepth = pad * 0.3, Opacity = 0.5, Color = Colors.Black },
        });

        Brush soft = new SolidColorBrush(Color.FromArgb(0xC8, 255, 255, 255));
        Brush dim = new SolidColorBrush(Color.FromArgb(0x96, 255, 255, 255));
        Brush light = new SolidColorBrush(Lighter(accent));
        Grid right = new() { Margin = new Thickness(side + 2 * pad, pad * 1.1, pad, pad) };
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        StackPanel names = new() { VerticalAlignment = VerticalAlignment.Top };
        double big = Math.Clamp(height * 0.13, 11, 26);
        string status = t == null || state.PlayStateName == "stopped" ? loc["taskbar.stopped"] : state.IsPlaying ? loc["taskbar.playing"] : loc["taskbar.paused"];
        StackPanel statusLine = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, unit * 0.4) };
        statusLine.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(state.IsPlaying ? "M0,0 L0,10 L8,5 Z" : t != null && state.PlayStateName != "stopped" ? "M0,0 H3 V10 H0 Z M5,0 H8 V10 H5 Z" : "M0,0 H9 V9 H0 Z"),
            Fill = light, Width = unit * 0.75, Height = unit * 0.85, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, unit * 0.5, 0),
        });
        TextBlock statusText = CardText(status.ToUpperInvariant(), unit * 0.85, light, bold: true);
        statusLine.Children.Add(statusText);
        names.Children.Add(statusLine);
        TextBlock title = CardText(t?.Title ?? loc["np.nothing"], big, Brushes.White, bold: true, font: CardTitleFont);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxHeight = big * 2.7;
        title.TextTrimming = TextTrimming.WordEllipsis;
        names.Children.Add(title);
        if (t != null)
        {
            TextBlock artist = CardText(string.IsNullOrWhiteSpace(t.Artist) ? loc["np.unknown_artist"] : t.Artist, big * 0.7, soft);
            artist.Margin = new Thickness(0, big * 0.15, 0, 0);
            names.Children.Add(artist);
            string album = t.Album + (t.Year.Length >= 4 ? (t.Album.Length > 0 ? " · " : "") + t.Year[..4] : "");
            if (!string.IsNullOrWhiteSpace(album))
            {
                TextBlock albumText = CardText(album, big * 0.6, dim);
                albumText.Margin = new Thickness(0, big * 0.1, 0, 0);
                names.Children.Add(albumText);
            }
        }
        right.Children.Add(names);
        if (t != null && state.DurationMs > 0)
        {
            FrameworkElement progress = CardProgress(state.PositionMs, state.DurationMs, unit, light, dim);
            Grid.SetRow(progress, 1);
            right.Children.Add(progress);
        }
        root.Children.Add(right);
        return Render(root, width, height);
    }

    /// <summary>A film's or DVD's card: the picture playing now (or its poster), with a soft shade at the foot holding the
    /// DVD badge, the title, the artist or show, the chapter, and the progress with the chapters marked.</summary>
    private BitmapSource DrawVideoCard(int width, int height)
    {
        HtpcVideo.VideoItem item = moviePlayer.CurrentItem!;
        double pad = Math.Max(6, height * 0.06);
        double unit = Math.Clamp(height * 0.05, 8, 15);
        Grid root = new() { Width = width, Height = height, ClipToBounds = true, Background = Brushes.Black };
        ImageSource? picture = moviePlayer.FrameSnapshot();
        if (picture == null && !string.IsNullOrEmpty(item.Poster) && System.IO.File.Exists(item.Poster))
        {
            try { picture = ImageTools.DecodeUntrusted(System.IO.File.ReadAllBytes(item.Poster), width); } catch { /* no poster */ }
        }
        if (picture != null) root.Children.Add(new Image { Source = picture, Stretch = Stretch.UniformToFill });
        root.Children.Add(new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.35),
                new GradientStop(Color.FromArgb(0xEC, 0x05, 0x05, 0x0A), 1),
            }, 90),
        });
        if (moviePlayer.PlayingDisc)
        {
            Border badge = new()
            {
                Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), CornerRadius = new CornerRadius(unit * 0.3), Padding = new Thickness(unit * 0.5, unit * 0.2, unit * 0.5, unit * 0.2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(pad),
                Child = CardText("DVD", unit * 0.85, Brushes.White, bold: true),
            };
            root.Children.Add(badge);
        }
        Brush soft = new SolidColorBrush(Color.FromArgb(0xD0, 255, 255, 255));
        StackPanel foot = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(pad) };
        double big = Math.Clamp(height * 0.1, 11, 24);
        foot.Children.Add(CardText(item.Title, big, Brushes.White, bold: true, font: CardTitleFont));
        List<string> line = new();
        if (!string.IsNullOrWhiteSpace(item.Artist)) line.Add(item.Artist!);
        else if (!string.IsNullOrWhiteSpace(item.Show)) line.Add(item.Show + (item.Season is int s && item.Episode is int e ? $" · S{s:00}E{e:00}" : ""));
        int chapters = moviePlayer.ChapterTotal, chapter = moviePlayer.ChapterNow;
        if (chapters > 1 && chapter >= 0) line.Add(loc.Format("taskbar.chapter", chapter + 1, chapters));
        if (!moviePlayer.IsPlaying) line.Add(loc["taskbar.paused"]);
        if (line.Count > 0)
        {
            TextBlock sub = CardText(string.Join(" · ", line), big * 0.62, soft);
            sub.Margin = new Thickness(0, big * 0.12, 0, unit * 0.5);
            foot.Children.Add(sub);
        }
        if (moviePlayer.LengthMs > 0)
        {
            foot.Children.Add(CardProgress(moviePlayer.TimeMs, moviePlayer.LengthMs, unit, new SolidColorBrush(Lighter(accent)), soft, chapters is > 1 and <= 40 ? chapters : 0));
        }
        root.Children.Add(foot);
        return Render(root, width, height);
    }

    private static Color Lighter(Color c) => Color.FromRgb((byte)(c.R + (255 - c.R) * 0.55), (byte)(c.G + (255 - c.G) * 0.55), (byte)(c.B + (255 - c.B) * 0.55));

    private static BitmapSource Render(FrameworkElement root, int width, int height)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        RenderTargetBitmap bmp = new(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        return bmp;
    }

    /// <summary>A picture handed to Windows as a 32-bit DIB (premultiplied, as it wants), deleted after.</summary>
    private static void SetBitmap(BitmapSource source, Action<IntPtr> use)
    {
        BitmapSource pixels = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int w = pixels.PixelWidth, h = pixels.PixelHeight;
        BITMAPINFO bmi = new() { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        IntPtr hbmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (hbmp == IntPtr.Zero) return;
        try
        {
            pixels.CopyPixels(new Int32Rect(0, 0, w, h), bits, w * h * 4, w * 4);
            use(hbmp);
        }
        finally
        {
            DeleteObject(hbmp);
        }
    }
}
