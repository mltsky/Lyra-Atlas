using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's start: a small square card in the middle of the screen (the app's icon, its name, how far the
/// library has loaded) instead of the TV mode's full-screen splash. It fades away once the desktop window is up and the
/// library is in (or after a while, whatever happens).
/// </summary>
public sealed class DesktopSplash : Window
{
    private readonly TextBlock status = new() { FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border fill = new() { Height = 4, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(2) };
    private readonly Border shine = new() { Height = 4, Width = 46, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
    private const double BarWidth = 220;
    private bool closing;

    public DesktopSplash(string name, string version, Color accent, bool movies)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        Width = 420;
        Height = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        StackPanel inside = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

        // the icon (from a 512 px picture: sharp at any screen scale), with a soft glow of the accent behind it
        Grid mark = new() { Width = 118, Height = 118, Margin = new Thickness(0, 0, 0, 18) };
        mark.Children.Add(new Border
        {
            Width = 104, Height = 104, CornerRadius = new CornerRadius(30), Background = new SolidColorBrush(accent),
            Opacity = 0.35, Effect = new BlurEffect { Radius = 34, RenderingBias = RenderingBias.Quality },
        });
        Image icon = new() { Width = 104, Height = 104, Stretch = Stretch.Uniform };
        try
        {
            BitmapImage png = new();
            png.BeginInit();
            png.UriSource = new Uri(movies ? "pack://application:,,,/Assets/atlas.png" : "pack://application:,,,/Assets/lyra.png");
            png.CacheOption = BitmapCacheOption.OnLoad;
            png.EndInit();
            icon.Source = png;
        }
        catch
        {
            try { icon.Source = BitmapFrame.Create(new Uri(movies ? "pack://application:,,,/Assets/movies.ico" : "pack://application:,,,/Assets/app.ico")); }
            catch { /* no icon */ }
        }
        mark.Children.Add(icon);
        inside.Children.Add(mark);

        inside.Children.Add(new TextBlock
        {
            Text = name, FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
        });
        inside.Children.Add(new TextBlock
        {
            Text = version, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 22),
        });

        fill.Background = new LinearGradientBrush(Color.FromArgb(0xC0, accent.R, accent.G, accent.B), accent, 0);
        shine.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0x70, 255, 255, 255), 0.5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
        }, 0);
        Grid bar = new() { Width = BarWidth, Height = 4, ClipToBounds = true };
        bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
        bar.Children.Add(fill);
        bar.Children.Add(shine);
        inside.Children.Add(bar);
        inside.Children.Add(status);

        // a dark card lit from the top by the accent
        Grid card = new();
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(DesktopLook.R(24)),
            Background = new LinearGradientBrush(Color.FromRgb(0x1C, 0x1F, 0x2B), Color.FromRgb(0x0F, 0x11, 0x17), 90),
        });
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(DesktopLook.R(24)),
            Background = new RadialGradientBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B), Colors.Transparent)
            {
                Center = new Point(0.5, 0), GradientOrigin = new Point(0.5, 0), RadiusX = 0.9, RadiusY = 0.75,
            },
        });
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(DesktopLook.R(24)),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(0x38, 255, 255, 255), Color.FromArgb(0x0C, 255, 255, 255), 90),
            BorderThickness = new Thickness(1),
            Child = inside,
        });
        Content = new Border
        {
            Margin = new Thickness(28),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black },
            Child = card,
        };

        Opacity = 0;
        TranslateTransform rise = new(0, 16);
        ((FrameworkElement)Content).RenderTransform = rise;
        Loaded += (_, _) =>
        {
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
            // the light running along the bar while it loads
            TranslateTransform run = new(-46, 0);
            shine.RenderTransform = run;
            run.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-46, BarWidth, TimeSpan.FromMilliseconds(1400)) { RepeatBehavior = RepeatBehavior.Forever });
        };
    }

    /// <summary>How far the library has loaded (0 to 1; below 0: still connecting).</summary>
    public void Progress(double share, string text)
    {
        status.Text = text;
        double w = share < 0 ? 0 : Math.Clamp(share, 0, 1) * BarWidth;
        fill.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Fades away and closes.</summary>
    public void Finish()
    {
        if (closing) return;
        closing = true;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        away.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, away);
    }
}
