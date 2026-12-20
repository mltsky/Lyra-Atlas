using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Frosted glass for a card (a menu, the settings): what is behind the card in the window, blurred and darkened (or made
/// lighter, in the light look), only within the card. The rest of the window stays as it is.
/// What is behind is a still picture of the window taken as the card opens (at half size: the blur hides it), not a live
/// one: a live picture made the blur run again at every frame of the window's moving parts (the particles, the lines,
/// the visualizer), which made the settings slow. Without the blur (Settings › Look), the card only darkens.
/// </summary>
public sealed class DeskGlass : Grid
{
    /// <summary>The blur (off: the cards are only a dark or light tint).</summary>
    public static bool BlurOn { get; set; } = true;

    private readonly Visual scene;
    private readonly FrameworkElement card;
    private readonly Rectangle picture = new() { IsHitTestVisible = false };
    private readonly Rectangle tone = new() { IsHitTestVisible = false };
    private readonly ImageBrush brush;
    private DesktopLook look;
    private readonly double blur;
    private double radius;

    /// <param name="scene">What the window shows (not the card's own layer: a picture of itself would never end).</param>
    /// <param name="card">The card the glass is behind (its place in the window is read from it).</param>
    public DeskGlass(Visual scene, FrameworkElement card, DesktopLook look, double cornerRadius, double blurRadius = 26)
    {
        this.scene = scene;
        this.card = card;
        blur = blurRadius;
        radius = cornerRadius;
        IsHitTestVisible = false;
        this.look = look;
        brush = new ImageBrush { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        // (larger than the card by the blur, so its edges aren't faded in: they're cut off by the card's rounded edge)
        picture.Fill = brush;
        picture.Margin = new Thickness(-blur);
        picture.Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        tone.Fill = DesktopLook.Frozen(ToneNow(look));
        Children.Add(picture);
        Children.Add(tone);
        SizeChanged += (_, _) => Place();
        // (follows the card while it moves or grows; let go once it's gone)
        EventHandler follow = (_, _) => Place();
        Loaded += (_, _) =>
        {
            card.LayoutUpdated -= follow;
            card.LayoutUpdated += follow;
            SnapshotSoon();
            Place();
        };
        Unloaded += (_, _) => card.LayoutUpdated -= follow;
        // (following the card only while it's shown)
        IsVisibleChanged += (_, _) =>
        {
            card.LayoutUpdated -= follow;
            if (IsVisible && IsLoaded)
            {
                SnapshotSoon();
                card.LayoutUpdated += follow;
                Place();
            }
        };
    }

    /// <summary>The color over the blur: dark and fairly strong, or white in the light look.</summary>
    public static Color Tone(DesktopLook look) => look.Light ? Color.FromArgb(0xB4, 0xF8, 0xF8, 0xFA) : Color.FromArgb(0xA0, 0x14, 0x15, 0x19);

    /// <summary>Without the blur the tint is stronger (it is all there is).</summary>
    private static Color ToneNow(DesktopLook look)
    {
        Color c = Tone(look);
        return BlurOn ? c : Color.FromArgb(look.Light ? (byte)0xEC : (byte)0xE6, c.R, c.G, c.B);
    }

    /// <summary>The picture taken just after the card is first drawn (so a menu opens at once; the blur fades in under
    /// it a moment later, while the card itself is still fading in).</summary>
    private void SnapshotSoon()
    {
        tone.Fill = DesktopLook.Frozen(ToneNow(look));
        picture.Opacity = 0;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible) return;
            Snapshot();
            picture.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.DeskMs(140)));
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>A still picture of the window behind (a third of its size), taken as the card shows.</summary>
    public void Snapshot()
    {
        tone.Fill = DesktopLook.Frozen(ToneNow(look));
        picture.Visibility = BlurOn ? Visibility.Visible : Visibility.Collapsed;
        if (!BlurOn || scene is not FrameworkElement fe || fe.ActualWidth < 1 || fe.ActualHeight < 1) return;
        try
        {
            const double scale = 0.33;   // (a third: the blur hides it, and the picture is taken faster)
            int w = Math.Max(1, (int)(fe.ActualWidth * scale)), h = Math.Max(1, (int)(fe.ActualHeight * scale));
            DrawingVisual dv = new();
            using (DrawingContext dc = dv.RenderOpen())
                dc.DrawRectangle(new VisualBrush(scene) { Stretch = Stretch.Fill }, null, new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
            RenderTargetBitmap shot = new(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            shot.Render(dv);
            shot.Freeze();
            brush.ImageSource = shot;
        }
        catch
        {
            // (not on screen yet)
        }
    }

    public void SetLook(DesktopLook look, double cornerRadius)
    {
        this.look = look;
        tone.Fill = DesktopLook.Frozen(ToneNow(look));
        radius = cornerRadius;
        Place();
    }

    private Rect lastBox = Rect.Empty;
    private Size clipSize;
    private double clipRadius = -1;

    /// <summary>The part of the window behind the card (the card may be in a menu, a window of its own).</summary>
    private void Place()
    {
        // (a card out of sight — the settings closed — costs nothing: its layout passes are skipped)
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0 || PresentationSource.FromVisual(this) == null || PresentationSource.FromVisual(scene) == null) return;
        try
        {
            Point mine = PointToScreen(new Point(-blur, -blur));
            Point origin = ((FrameworkElement)scene).PointToScreen(new Point(0, 0));
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            Rect box = new((mine.X - origin.X) / dpi.DpiScaleX, (mine.Y - origin.Y) / dpi.DpiScaleY, ActualWidth + blur * 2, ActualHeight + blur * 2);
            if (box != lastBox)
            {
                lastBox = box;
                brush.Viewbox = box;
            }
            Size size = new(ActualWidth, ActualHeight);
            if (size != clipSize || radius != clipRadius)
            {
                clipSize = size;
                clipRadius = radius;
                Geometry clip = new RectangleGeometry(new Rect(size), radius, radius);
                clip.Freeze();
                Clip = clip;
            }
        }
        catch (InvalidOperationException)
        {
            // not on screen yet
        }
    }
}

/// <summary>
/// A scrolling view in the desktop mode's manner: a thin bar (no Windows scroll bar) that shows under the mouse and can
/// be dragged, smooth wheel scrolling, and the top and bottom fading out when there is more that way.
/// </summary>
public sealed class DeskScrollViewer : ScrollViewer
{
    private static ControlTemplate? template;
    private readonly GradientStop fadeTop = new(Colors.Black, 0), fadeTopEnd = new(Colors.Black, 0.06),
        fadeBottomStart = new(Colors.Black, 0.94), fadeBottom = new(Colors.Black, 1);
    private double target = -1;
    private bool animating;

    public DeskScrollViewer()
    {
        Template = template ??= MakeTemplate();
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        LinearGradientBrush mask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(fadeTop);
        mask.GradientStops.Add(fadeTopEnd);
        mask.GradientStops.Add(fadeBottomStart);
        mask.GradientStops.Add(fadeBottom);
        OpacityMask = mask;
        ScrollChanged += (_, _) => Fade();
        SizeChanged += (_, _) => Fade();
        PreviewMouseWheel += (_, e) =>
        {
            if (ScrollableHeight <= 0) return;
            double from = target >= 0 && animating ? target : VerticalOffset;
            target = Math.Clamp(from - e.Delta * 1.1, 0, ScrollableHeight);
            if (!animating)
            {
                animating = true;
                CompositionTarget.Rendering += Step;
            }
            e.Handled = true;
        };
    }

    /// <summary>The bar's color.</summary>
    public Brush BarBrush
    {
        set => Tag = value;
    }

    private void Step(object? sender, EventArgs e)
    {
        double diff = target - VerticalOffset;
        if (Math.Abs(diff) < 0.5 || !IsVisible)
        {
            ScrollToVerticalOffset(target);
            animating = false;
            CompositionTarget.Rendering -= Step;
            return;
        }
        ScrollToVerticalOffset(VerticalOffset + diff * 0.22);
    }

    private void Fade()
    {
        double f = Math.Min(0.2, 28 / Math.Max(1, ActualHeight));
        fadeTopEnd.Offset = f;
        fadeBottomStart.Offset = 1 - f;
        fadeTop.Color = VerticalOffset > 1 ? Colors.Transparent : Colors.Black;
        fadeBottom.Color = VerticalOffset < ScrollableHeight - 1 ? Colors.Transparent : Colors.Black;
    }

    private static ControlTemplate MakeTemplate()
    {
        const string xaml = """
            <ControlTemplate TargetType="ScrollViewer"
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Grid x:Name="Root" Background="Transparent">
                <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" CanContentScroll="{TemplateBinding CanContentScroll}" Margin="{TemplateBinding Padding}" />
                <ScrollBar x:Name="PART_VerticalScrollBar" HorizontalAlignment="Right" Width="2.5" Margin="0,8,3,8" Opacity="0" SnapsToDevicePixels="False"
                           Minimum="0" Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}"
                           Value="{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}"
                           Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" Cursor="Arrow">
                  <ScrollBar.Template>
                    <ControlTemplate TargetType="ScrollBar">
                      <Track x:Name="PART_Track" IsDirectionReversed="True">
                        <Track.Thumb>
                          <Thumb>
                            <Thumb.Template>
                              <ControlTemplate TargetType="Thumb">
                                <Border CornerRadius="2" MinHeight="36" SnapsToDevicePixels="False" Background="{Binding Tag, RelativeSource={RelativeSource AncestorType=ScrollViewer}}" />
                              </ControlTemplate>
                            </Thumb.Template>
                          </Thumb>
                        </Track.Thumb>
                      </Track>
                    </ControlTemplate>
                  </ScrollBar.Template>
                </ScrollBar>
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                  <Setter TargetName="PART_VerticalScrollBar" Property="Opacity" Value="0.55" />
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        return (ControlTemplate)XamlReader.Parse(xaml);
    }
}
