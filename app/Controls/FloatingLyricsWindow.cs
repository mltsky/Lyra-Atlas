using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Interop;
using System.Windows.Threading;

using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// The line being sung, on its own over everything else: no window frame, no background, nothing but the words
/// (Settings › Lyrics › Floating lyrics, and its shortcut). It is dragged anywhere with the mouse and opens again where
/// it was left; a right click closes it. The shadow behind the letters can be switched off in the settings.
/// </summary>
public sealed class FloatingLyricsWindow : Window
{
    private readonly IScreenHost host;
    private readonly TextBlock line = new()
    {
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock roman = new()
    {
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private string shown = "", shownUnder = "";
    private Point grabbed;
    private bool dragging;

    public FloatingLyricsWindow(IScreenHost host)
    {
        this.host = host;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = Math.Clamp(host.Config.FloatingLyricsWidth, 320, 2400);
        StackPanel body = new() { Margin = new Thickness(10) };
        body.Children.Add(line);
        body.Children.Add(roman);
        Content = new Border { Background = Brushes.Transparent, Child = body, Cursor = Cursors.SizeAll };
        Paint();

        // dragged anywhere on the screen; a right click closes it
        MouseLeftButtonDown += (_, e) =>
        {
            grabbed = e.GetPosition(this);
            dragging = CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (!dragging) return;
            Point now = e.GetPosition(this);
            Left += now.X - grabbed.X;
            Top += now.Y - grabbed.Y;
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            Remember();
        };
        MouseRightButtonUp += (_, _) => Close();
        MouseWheel += (_, e) =>
        {
            // the wheel makes the letters bigger or smaller
            host.Config.FloatingLyricsSize = Math.Clamp(host.Config.FloatingLyricsSize + (e.Delta > 0 ? 2 : -2), 14, 96);
            host.Config.Save();
            Paint();
        };
        // not in Alt+Tab and not on the taskbar: it is a label over the screen, not a window to switch to
        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            int style = GetWindowLong(handle, GwlExStyle);
            SetWindowLong(handle, GwlExStyle, (style | ExToolWindow) & ~ExAppWindow);
        };
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            Remember();
        };
    }

    private const int GwlExStyle = -20, ExToolWindow = 0x00000080, ExAppWindow = 0x00040000;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int which);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int which, int value);

    /// <summary>Where it was left, so it opens there next time.</summary>
    private void Remember()
    {
        host.Config.FloatingLyricsX = Math.Round(Left);
        host.Config.FloatingLyricsY = Math.Round(Top);
        host.Config.Save();
    }

    /// <summary>The letters: their size, colour and shadow (Settings › Lyrics › Floating lyrics).</summary>
    public void Paint()
    {
        AppConfig c = host.Config;
        line.FontSize = Math.Clamp(c.FloatingLyricsSize, 14, 96);
        line.FontWeight = FontWeights.SemiBold;
        line.FontStyle = c.FloatingLyricsItalic ? FontStyles.Italic : FontStyles.Normal;
        roman.FontStyle = line.FontStyle;
        line.Foreground = Brushes.White;
        roman.FontSize = Math.Max(11, line.FontSize * 0.62);
        roman.Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255));
        Effect? shadow = c.FloatingLyricsShadow
            ? new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.95, Color = Colors.Black }
            : null;
        Topmost = c.FloatingLyricsOnTop;
        line.Effect = shadow;
        roman.Effect = shadow;
        Width = Math.Clamp(c.FloatingLyricsWidth, 320, 2400);
    }

    /// <summary>Opens it where it was left (or in the middle, along the foot, the first time).</summary>
    public void ShowSaved()
    {
        AppConfig c = host.Config;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Show();
        // (where it was left, if that is still on a screen — a monitor taken away or a changed layout would leave it out of sight)
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        if (c.FloatingLyricsX is double x && c.FloatingLyricsY is double y && x > vl - Width + 80 && x < vl + vw - 80 && y > vt - 20 && y < vt + vh - 30)
        {
            Left = x;
            Top = y;
        }
        else
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = SystemParameters.PrimaryScreenHeight * 0.78;
        }
        CrashLog.Mark($"floating lyrics: shown at {Left:0},{Top:0} (screens {vl:0},{vt:0} {vw:0}x{vh:0})");
        Tick();
    }

    private void Tick()
    {
        LyricsDoc? doc = host.CurrentLyrics;
        string text = "";
        string under = "";
        if (doc != null && doc.Lines.Count > 0)
        {
            int at = doc.IsSynced ? doc.IndexAt(host.PositionMs) : -1;
            if (at >= 0 && at < doc.Lines.Count)
            {
                text = doc.Lines[at].Text;
                if (host.Config.FloatingLyricsRoman && Romanizer.NeedsRomanization(text)) under = host.Romanizer.TryGet(text) ?? "";
            }
        }
        // (the romanization may come a moment after the line: it is shown when it does)
        if (text == shown && under == shownUnder) return;
        shown = text;
        shownUnder = under;
        line.Text = text.Length > 0 ? text : "♪";   // (between lines, or without synced lyrics: a faint note, so it can be found and dragged)
        line.Opacity = text.Length > 0 ? 1 : 0.35;
        roman.Text = under;
        roman.Visibility = under.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
