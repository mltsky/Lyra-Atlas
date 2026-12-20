using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using WpfPath = System.Windows.Shapes.Path;
using HtpcPlayer.Screens;

using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's colors and fonts: a base, "app" (the app's theme: its colors and fonts), "dark" or "light" (their own
/// plain colors; the accent stays the theme's), mixed as asked with the song's cover blurred behind everything and with the
/// cover's colors (a soft gradient of them over the base). Mixed, the panels become see-through so the mix shows.
/// </summary>
public sealed class DesktopLook
{
    public string Mode { get; }
    public bool Light => Mode == "light";
    public Color Background { get; }
    public Color Panel { get; }          // the filter column, the playback bar, an opened album
    public Color Text { get; }
    public Color Secondary { get; }
    public Color Dim { get; }
    public Color Accent { get; }
    public Color Hover { get; }
    public Color Divider { get; }
    public FontFamily Font { get; }
    public FontFamily TitleFont { get; }

    public Brush BackgroundBrush { get; }
    public Brush PanelBrush { get; }
    public Brush TextBrush { get; }
    public Brush SecondaryBrush { get; }
    public Brush DimBrush { get; }
    public Brush AccentBrush { get; }
    public Brush HoverBrush { get; }
    public Brush DividerBrush { get; }

    /// <summary>The song's cover, blurred, shows behind everything (the "app" look).</summary>
    public bool CoverBehind { get; }

    /// <summary>The look the settings ask for.</summary>
    public static DesktopLook From(IDesktopHost host)
    {
        Core.AppConfig c = host.Config;
        if (!c.DesktopMixMigrated)
        {
            // (before 2.5 the blurred cover showed only with the app's look: the dark and light looks stay plain)
            c.DesktopMixMigrated = true;
            if (c.DesktopTheme is "dark" or "light") c.DesktopCoverBehind = false;
        }
        if (!c.DesktopJumpMigrated)
        {
            c.DesktopJumpMigrated = true;
            c.DesktopTypeJump = "artist_album";
        }
        Corners = c.DesktopCorners;
        return new DesktopLook(c.DesktopTheme, host.Style, c.DesktopCoverBehind, c.DesktopGlow, c.DesktopCaps, c.DesktopTabCard, c.DesktopTint);
    }

    /// <summary>
    /// The dark look with the same details (glow, capitals...): for what sits on the cover's deep colors in the light look
    /// (an opened album, the playback bar), so its text stays light on them.
    /// </summary>
    public static DesktopLook Dark(IDesktopHost host)
    {
        Core.AppConfig c = host.Config;
        return new DesktopLook("dark", host.Style, false, c.DesktopGlow, c.DesktopCaps, c.DesktopTabCard, false);
    }

    /// <summary>The light look with the same details: for what sits on a light card in a dark look (its text dark).</summary>
    public static DesktopLook LightOf(IDesktopHost host)
    {
        Core.AppConfig c = host.Config;
        return new DesktopLook("light", host.Style, false, c.DesktopGlow, c.DesktopCaps, c.DesktopTabCard, false);
    }

    /// <summary>The cover's colors deep and bold under the opened album and the playback bar, in every look (Settings › Look).</summary>
    public static bool DeepIn(IDesktopHost host, DesktopLook look) => look.Light && host.Config.DesktopDeepColors;

    /// <summary>The corners' style (Settings › Look): square, soft (as drawn) or round.</summary>
    public static string Corners { get; set; } = "soft";

    /// <summary>A corner's radius in the corners' style (square: none; round: about twice as round).</summary>
    public static double R(double radius) => Corners switch
    {
        "square" => 0,
        "round" => radius * 2,
        _ => radius,
    };

    /// <summary>The song's cover's colors mixed over the base (a soft gradient that follows the song).</summary>
    public bool Tint { get; }

    /// <summary>Something mixed in behind (the cover blurred or its colors): the panels see-through.</summary>
    public bool Mixed => CoverBehind || Tint;

    /// <summary>The secondary text, fainter still (a romanized name after its title).</summary>
    public Brush Faint { get; }

    /// <summary>Tabs and categories in capitals (Settings › Look).</summary>
    public bool Caps { get; }

    /// <summary>The chosen view tab on a card (else bold and underlined only).</summary>
    public bool TabCard { get; }

    /// <summary>A glow in the accent on what is chosen or playing (null: none).</summary>
    public Effect? Glow { get; }

    /// <summary>The frame of a chosen row: the accent, moving as the app's selection motion (Appearance › Lists) asks; null when still.</summary>
    public Brush? Moving { get; }

    /// <summary>A tab's or category's name as the look writes it.</summary>
    public string Tab(string text) => Caps ? text.ToUpper(System.Globalization.CultureInfo.CurrentCulture) : text;

    public DesktopLook(string mode, ScreenTheme theme, bool coverBehind = true, bool glow = false, bool caps = false, bool tabCard = true, bool tint = false)
    {
        Tint = tint;
        Caps = caps;
        TabCard = tabCard;
        Mode = mode is "dark" or "light" ? mode : "app";
        FontFamily plain = new("Segoe UI Variable Text, Segoe UI");
        switch (Mode)
        {
            case "light":
                Background = Color.FromRgb(0xF3, 0xF3, 0xF5);
                Panel = Color.FromRgb(0xFF, 0xFF, 0xFF);
                Text = Color.FromRgb(0x17, 0x18, 0x1B);
                Secondary = Color.FromRgb(0x4A, 0x4D, 0x55);
                Dim = Color.FromRgb(0x8A, 0x8D, 0x95);
                Hover = Color.FromArgb(0x12, 0, 0, 0);
                Divider = Color.FromArgb(0x1A, 0, 0, 0);
                // a light accent on white is hard to read: darkened until it stands out
                Accent = Darken(theme.Accent, 0.45);
                Font = plain;
                TitleFont = plain;
                break;
            case "dark":
                Background = Color.FromRgb(0x12, 0x13, 0x16);
                Panel = Color.FromRgb(0x1A, 0x1B, 0x1F);
                Text = Color.FromRgb(0xF2, 0xF2, 0xF4);
                Secondary = Color.FromRgb(0xB4, 0xB6, 0xBC);
                Dim = Color.FromRgb(0x7C, 0x7F, 0x88);
                Hover = Color.FromArgb(0x14, 255, 255, 255);
                Divider = Color.FromArgb(0x1C, 255, 255, 255);
                Accent = theme.Accent;
                Font = plain;
                TitleFont = plain;
                break;
            default:
                Background = Color.FromRgb(0x0E, 0x0F, 0x12);
                Panel = Color.FromArgb(0x66, 0x08, 0x09, 0x0C);
                Text = theme.Text;
                Secondary = theme.Secondary;
                Dim = theme.Dim;
                Hover = Color.FromArgb(0x18, 255, 255, 255);
                Divider = Color.FromArgb(0x20, 255, 255, 255);
                Accent = theme.Accent;
                Font = theme.Font;
                TitleFont = theme.TitleFont;
                break;
        }

        CoverBehind = coverBehind;
        if (Mixed)
        {
            // the panels let the mix through (in the base's own tone)
            if (Mode == "light") Panel = Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF);
            else if (Mode == "dark") Panel = Color.FromArgb(0x70, 0x0C, 0x0D, 0x10);
        }
        if (glow)
        {
            DropShadowEffect g = new() { Color = Accent, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.85 };
            g.Freeze();
            Glow = g;
        }
        if (SelectionMark.Motion != "off") Moving = new SelectionMark(SelectionKind.Outline, Accent, 1).Frame;
        BackgroundBrush = Frozen(Background);
        PanelBrush = Frozen(Panel);
        TextBrush = Frozen(Text);
        SecondaryBrush = Frozen(Secondary);
        DimBrush = Frozen(Dim);
        AccentBrush = Frozen(Accent);
        HoverBrush = Frozen(Hover);
        DividerBrush = Frozen(Divider);
        Faint = Frozen(Color.FromArgb((byte)(Secondary.A * 0.5), Secondary.R, Secondary.G, Secondary.B));
        Line = MakeLine(Divider, Accent, SelectionMark.Motion, Light);
    }

    /// <summary>The faint lines between the panels: the divider's color, moving as the app's selection motion (a soft accent passing along).</summary>
    public Brush Line { get; }

    private static Brush MakeLine(Color divider, Color accent, string motion, bool light)
    {
        // (on the dark looks, fainter still: barely there)
        if (!light) divider = Color.FromArgb((byte)(divider.A / 4), divider.R, divider.G, divider.B);
        Color lit = Color.FromArgb((byte)(light ? 0x80 : 0x22), accent.R, accent.G, accent.B);
        System.Windows.Media.Animation.SineEase ease = new() { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        switch (motion)
        {
            case "pulse":
                {
                    SolidColorBrush b = new(lit);
                    var pulse = new System.Windows.Media.Animation.DoubleAnimation(0.9, 0.2, Motion.DeskSec(1.6))
                    {
                        AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, EasingFunction = ease,
                    };
                    System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(pulse, 20);   // (a slow glow: 20 frames a second are plenty)
                    b.BeginAnimation(Brush.OpacityProperty, pulse);
                    return b;
                }
            case "wave":
                {
                    LinearGradientBrush b = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    for (int i = 0; i < 3; i++)
                    {
                        GradientStop stop = new(divider, i / 2.0);
                        b.GradientStops.Add(stop);
                        var wave = new System.Windows.Media.Animation.ColorAnimation(divider, lit, Motion.DeskSec(1.2))
                        {
                            AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                            BeginTime = TimeSpan.FromSeconds(-0.8 * i), EasingFunction = ease,
                        };
                        System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(wave, 20);
                        stop.BeginAnimation(GradientStop.ColorProperty, wave);
                    }
                    return b;
                }
            case "sweep":
                {
                    // a soft light running along the line
                    LinearGradientBrush b = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    b.GradientStops.Add(new GradientStop(divider, 0.38));
                    b.GradientStops.Add(new GradientStop(lit, 0.5));
                    b.GradientStops.Add(new GradientStop(divider, 0.62));
                    TranslateTransform run = new();
                    b.RelativeTransform = run;
                    var along = new System.Windows.Media.Animation.DoubleAnimation(-1, 1, Motion.DeskSec(3.2)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                    System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(along, 24);
                    run.BeginAnimation(TranslateTransform.XProperty, along);
                    run.BeginAnimation(TranslateTransform.YProperty, along);
                    return b;
                }
            default:
                return Frozen(divider);
        }
    }

    /// <summary>The shade over the blurred cover, in the base's tone (dark over a dark base, light over the light one).</summary>
    public Color CoverShade => Mode == "light" ? Color.FromArgb(0xC4, 0xF3, 0xF3, 0xF5) : Color.FromArgb(0xB8, 0x0A, 0x0B, 0x0E);

    /// <summary>The cover's two colors toned for the background (dark and deep, or light and soft).</summary>
    public (Color, Color) TintColors(Color a, Color b)
    {
        Color Tone(Color c, double l, double maxS)
        {
            var (h, s, _) = Core.ColorTools.ToHsl(c);
            return Core.ColorTools.FromHsl(h, Math.Min(s, maxS), l);
        }
        return Light ? (Tone(a, 0.88, 0.5), Tone(b, 0.93, 0.4)) : (Tone(a, 0.16, 0.6), Tone(b, 0.08, 0.5));
    }

    /// <summary>The accent, a little see-through (a chosen row, the song playing).</summary>
    public Brush AccentSoft(byte alpha)
    {
        if (soft.TryGetValue(alpha, out Brush? hit)) return hit;
        SolidColorBrush b = new(Color.FromArgb(alpha, Accent.R, Accent.G, Accent.B));
        b.Freeze();
        soft[alpha] = b;
        return b;
    }

    private readonly Dictionary<byte, Brush> soft = new();

    private static Color Darken(Color c, double maxLuminance)
    {
        double l = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        if (l <= maxLuminance) return c;
        double f = maxLuminance / Math.Max(0.01, l);
        return Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }

    public static Brush Frozen(Color c)
    {
        SolidColorBrush b = new(c);
        b.Freeze();
        return b;
    }
}

/// <summary>
/// The desktop mode's icons: thin, drawn here (24×24), filled or outlined. Their color is the element's Foreground.
/// </summary>
public static class DesktopIcons
{
    // (filled: the shape painted; else its outline drawn)
    private static readonly Dictionary<string, (string Data, bool Filled)> Shapes = new()
    {
        ["play"] = ("M8,5.5 L19,12 L8,18.5 Z", true),
        ["pause"] = ("M7,5 H10.2 V19 H7 Z M13.8,5 H17 V19 H13.8 Z", true),
        ["prev"] = ("M6,6 H8 V18 H6 Z M18.5,6 L9.5,12 L18.5,18 Z", true),
        ["next"] = ("M16,6 H18 V18 H16 Z M5.5,6 L14.5,12 L5.5,18 Z", true),
        ["shuffle"] = ("M3.5,7 H7.5 C11.5,7 12.5,17 16.5,17 H20 M3.5,17 H7.5 C9.2,17 10.3,15.4 11.1,13.6 M13,10.4 C13.8,8.6 14.8,7 16.5,7 H20 M17,4 L20,7 L17,10 M17,14 L20,17 L17,20", false),
        ["repeat"] = ("M4.5,11 V9.5 A3,3 0 0 1 7.5,6.5 H19 M16,3.5 L19,6.5 L16,9.5 M19.5,13 V14.5 A3,3 0 0 1 16.5,17.5 H5 M8,14.5 L5,17.5 L8,20.5", false),
        ["repeat_one"] = ("M4.5,11 V9.5 A3,3 0 0 1 7.5,6.5 H19 M16,3.5 L19,6.5 L16,9.5 M19.5,13 V14.5 A3,3 0 0 1 16.5,17.5 H5 M8,14.5 L5,17.5 L8,20.5 M11,10.5 L12.5,9.5 V14.5", false),
        ["volume"] = ("M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9 A4,4 0 0 1 15.5,15 M18,6.5 A7.5,7.5 0 0 1 18,17.5", false),
        ["mute"] = ("M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9.5 L20.5,14.5 M20.5,9.5 L15.5,14.5", false),
        ["heart"] = ("M12,19.5 C12,19.5 4,14.3 4,8.9 A4.1,4.1 0 0 1 12,7.4 A4.1,4.1 0 0 1 20,8.9 C20,14.3 12,19.5 12,19.5 Z", true),
        ["ban"] = ("M12,3.5 A8.5,8.5 0 1 1 11.99,3.5 Z M6,6 L18,18", false),
        ["heart_off"] = ("M12,19.5 C12,19.5 4,14.3 4,8.9 A4.1,4.1 0 0 1 12,7.4 A4.1,4.1 0 0 1 20,8.9 C20,14.3 12,19.5 12,19.5 Z", false),
        ["star"] = ("M12,3.8 L14.5,9.1 L20.3,9.7 L15.9,13.6 L17.2,19.3 L12,16.3 L6.8,19.3 L8.1,13.6 L3.7,9.7 L9.5,9.1 Z", true),
        ["star_off"] = ("M12,3.8 L14.5,9.1 L20.3,9.7 L15.9,13.6 L17.2,19.3 L12,16.3 L6.8,19.3 L8.1,13.6 L3.7,9.7 L9.5,9.1 Z", false),
        ["search"] = ("M10.5,4.5 A6,6 0 1 1 10.4,4.5 Z M15,15 L20,20", false),
        ["clear"] = ("M7,7 L17,17 M17,7 L7,17", false),
        ["theme"] = ("M12,4 A8,8 0 1 1 11.9,4 Z M12,4 A8,8 0 0 1 12,20 Z", false),
        ["minimize"] = ("M6.5,12.5 H17.5", false),
        ["maximize"] = ("M6.5,6.5 H17.5 V17.5 H6.5 Z", false),
        ["restore"] = ("M6.5,9 H15 V17.5 H6.5 Z M9,6.5 H17.5 V15", false),
        ["close"] = ("M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5", false),
        ["mini"] = ("M3.5,5.5 H20.5 V18.5 H3.5 Z M12.5,11.5 H18 V16 H12.5 Z", false),
        ["tv"] = ("M3.5,5 H20.5 V16 H3.5 Z M8.5,19.5 H15.5", false),
        ["more"] = ("M5,12 A1.4,1.4 0 1 1 5,12.01 Z M12,12 A1.4,1.4 0 1 1 12,12.01 Z M19,12 A1.4,1.4 0 1 1 19,12.01 Z", false),
        ["sort"] = ("M4,7 H20 M4,12 H15 M4,17 H10", false),
        ["settings"] = ("M4,7.5 H11 M15,7.5 H20 M13,5 V10 M4,16.5 H7 M11,16.5 H20 M9,14 V19", false),
        ["queue"] = ("M4,6.5 H15 M4,11.5 H15 M4,16.5 H11 M17.5,9 V18.5 M17.5,18.5 A2,2 0 1 1 15.5,16.5 A2,2 0 0 1 17.5,18.5 M17.5,9 L20.5,8", false),
        ["back"] = ("M14.5,6 L8.5,12 L14.5,18", false),
        ["queue_next"] = ("M4,7 H15 M4,12 H15 M4,17 H10 M14,14.5 L19,17 L14,19.5 Z", false),
        ["tools"] = ("M14.5,5.5 A4,4 0 0 0 10,10.6 L4.8,15.8 A1.6,1.6 0 0 0 7.1,18.1 L12.3,12.9 A4,4 0 0 0 17.9,8.6 L15.6,10.9 L13.2,10.7 L13,8.3 Z", false),
        ["book"] = ("M12,6.5 C10,5 7,4.5 4,5 V18.5 C7,18 10,18.5 12,20 C14,18.5 17,18 20,18.5 V5 C17,4.5 14,5 12,6.5 Z M12,6.5 V20", false),
        ["eq"] = ("M6,4 V20 M12,4 V20 M18,4 V20 M3.5,15 H8.5 M9.5,8 H14.5 M15.5,13 H20.5", false),
        ["film"] = ("M3.5,6.5 H14.5 V17.5 H3.5 Z M14.5,10.5 L20.5,7 V17 L14.5,13.5", false),
        ["stop"] = ("M7,7 H17 V17 H7 Z", true),
        ["lyrics"] = ("M4,6.5 H15 M4,11 H15 M4,15.5 H10 M18.5,8 V17 M18.5,17 A2,2 0 1 1 16.5,15 A2,2 0 0 1 18.5,17", false),
        ["fullscreen"] = ("M4.5,9 V4.5 H9 M15,4.5 H19.5 V9 M19.5,15 V19.5 H15 M9,19.5 H4.5 V15", false),
        ["fullscreen_exit"] = ("M9,4.5 V9 H4.5 M19.5,9 H15 V4.5 M15,19.5 V15 H19.5 M4.5,15 H9 V19.5", false),
        ["back10"] = ("M5,12 A7,7 0 1 0 7.1,7 M4.5,4.5 V8 H8 M10.5,10 L11.5,9.5 V14.5 M14,10 H16 V14.5 H14 Z", false),
        ["fwd10"] = ("M19,12 A7,7 0 1 1 16.9,7 M19.5,4.5 V8 H16 M8.5,10 L9.5,9.5 V14.5 M12,10 H14 V14.5 H12 Z", false),
        ["up"] = ("M6,14.5 L12,8.5 L18,14.5", false),
        ["down"] = ("M6,9.5 L12,15.5 L18,9.5", false),
        ["right"] = ("M9.5,6 L15.5,12 L9.5,18", false),
        ["dot"] = ("M12,8 A4,4 0 1 1 11.99,8 Z", true),
        ["group"] = ("M8.5,9 A2.5,2.5 0 1 1 8.49,9 Z M4,18.5 C4,15.5 6,14 8.5,14 C11,14 13,15.5 13,18.5 M16,8 A2,2 0 1 1 15.99,8 Z M14.5,13 C17.5,12.5 20,14 20,17", false),
        ["sidebar"] = ("M4,5 H20 V19 H4 Z M9.5,5 V19", false),
        ["queue_add"] = ("M4,7 H15 M4,12 H15 M4,17 H11 M17,14 V20 M14,17 H20", false),
    };

    /// <summary>An icon of that size; its color follows <paramref name="color"/> (or the element's Foreground when null).</summary>
    public static FrameworkElement Make(string kind, double size, Brush? color = null, double stroke = 1.6)
    {
        (string data, bool filled) = Shapes.TryGetValue(kind, out var s) ? s : Shapes["more"];
        WpfPath path = new()
        {
            Data = Geometry.Parse(data),
            Stretch = Stretch.None,
            StrokeThickness = filled ? 0 : stroke,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            SnapsToDevicePixels = false,
        };
        if (kind == "more") { path.StrokeThickness = 0; filled = true; }
        if (color != null)
        {
            if (filled) path.Fill = color; else path.Stroke = color;
        }
        Viewbox box = new() { Width = size, Height = size, Stretch = Stretch.Uniform, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
        box.Tag = path;
        return box;
    }

    /// <summary>Changes an icon made by <see cref="Make"/> (its shape and color).</summary>
    public static void Set(FrameworkElement icon, string kind, Brush color)
    {
        if (icon.Tag is not WpfPath path) return;
        (string data, bool filled) = Shapes.TryGetValue(kind, out var s) ? s : Shapes["more"];
        if (kind == "more") filled = true;
        path.Data = Geometry.Parse(data);
        path.StrokeThickness = filled ? 0 : Math.Max(path.StrokeThickness, 1.6);
        path.Fill = filled ? color : null;
        path.Stroke = filled ? null : color;
    }
}

/// <summary>A flat button for the mouse: an icon (and maybe a text), a soft round highlight on hover, pressed darker.</summary>
public sealed class DeskButton : Border
{
    private readonly FrameworkElement icon;
    private readonly TextBlock? label;
    private string kind;
    private Brush color;
    private Brush hover = Brushes.Transparent;
    public event Action? Click;

    public DeskButton(string kind, double iconSize, Brush color, string? text = null, string? tooltip = null, double padding = 7)
    {
        this.kind = kind;
        this.color = color;
        icon = DesktopIcons.Make(kind, iconSize, color);
        Background = Brushes.Transparent;
        CornerRadius = new CornerRadius(DesktopLook.R(6));
        Padding = new Thickness(padding);
        Cursor = System.Windows.Input.Cursors.Hand;
        if (tooltip != null) ToolTip = tooltip;
        if (text == null) Child = icon;
        else
        {
            label = new TextBlock { Text = text, Foreground = color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 2, 0), FontSize = 13 };
            StackPanel row = new() { Orientation = Orientation.Horizontal };
            row.Children.Add(icon);
            row.Children.Add(label);
            Child = row;
        }
        MouseEnter += (_, _) => Background = hover;
        MouseLeave += (_, _) => Background = Brushes.Transparent;
        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Opacity = 0.7;
            CaptureMouse();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            bool inside = IsMouseCaptured && IsMouseOver;
            ReleaseMouseCapture();
            Opacity = 1;
            e.Handled = true;
            if (inside) Click?.Invoke();
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
    }

    public void SetLook(Brush color, Brush hoverBrush)
    {
        this.color = color;
        hover = hoverBrush;
        DesktopIcons.Set(icon, kind, color);
        if (label != null) label.Foreground = color;
    }

    public void SetKind(string newKind, Brush? newColor = null)
    {
        kind = newKind;
        if (newColor != null) color = newColor;
        DesktopIcons.Set(icon, kind, color);
    }

    public string Text
    {
        set { if (label != null) label.Text = value; }
    }
}
