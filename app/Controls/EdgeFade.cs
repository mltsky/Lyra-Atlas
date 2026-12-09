using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace HtpcPlayer.Controls;

/// <summary>
/// Esmaece com TRANSPARÊNCIA, em cima e embaixo, o que é cortado por um cabeçalho, rodapé ou borda de tela (álbuns e artistas cortados
/// pelas abas, filas, listas...). Nada fica preto: o conteúdo simplesmente vai ficando transparente e deixa ver o fundo.
///
/// COMO: uma única máscara de opacidade, ESTÁTICA, na própria lista (não em cada linha, e não refeita a cada quadro da rolagem).
/// O pincel usa coordenadas ABSOLUTAS (em pixels do próprio elemento), então não depende do tamanho do que está dentro dele.
/// Ele só é trocado quando muda o tamanho da lista ou quando uma borda passa a ter (ou deixa de ter) conteúdo escondido:
/// em cima depois que a lista rolou; embaixo enquanto ainda há mais para ver. Os pincéis prontos ficam em cache.
/// </summary>
public static class EdgeFade
{
    public static bool Enabled { get; private set; } = true;
    public static double Size { get; private set; } = 40;

    /// <summary>
    /// The edges also go out of focus: what the edge cuts is blurred as it fades (only thin strips at the edges are blurred).
    /// </summary>
    public static bool Blur { get; private set; }

    /// <summary>Tamanho máximo do esmaecimento em pixels (0 se desligado).</summary>
    public static double EffectiveSize => Enabled ? Size : 0;

    /// <summary>Disparado quando as opções mudam, para tudo que tem esmaecimento se atualizar.</summary>
    public static event Action? Changed;

    public static void Configure(bool enabled, double size, bool blur = false)
    {
        Enabled = enabled;
        Size = Math.Clamp(size, 8, 160);
        Blur = blur;
        Changed?.Invoke();
    }

    /// <summary>Altura da faixa para uma área visível dessa altura: 20% dela, entre 14 px e o tamanho escolhido.</summary>
    public static double ZoneFor(double viewportHeight) =>
        EffectiveSize <= 0 ? 0 : Math.Clamp(viewportHeight * 0.20, 14, Math.Max(14, EffectiveSize));

    private static readonly Dictionary<(int Zone, int Viewport, bool Top, bool Bottom), Brush> Cache = new();

    /// <summary>Curva suave ("smoothstep") de 0 a 1.</summary>
    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    private static Brush Build(int zone, int viewport, bool top, bool bottom)
    {
        LinearGradientBrush brush = new()
        {
            MappingMode = BrushMappingMode.Absolute,        // pixels do próprio elemento: não depende dos limites do conteúdo
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, viewport),
        };

        const int steps = 10;
        double ramp = zone / (double)viewport;               // fração da altura ocupada por cada rampa
        static Color Alpha(double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), 0, 0, 0);   // só o alfa importa numa máscara

        if (top)
        {
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                brush.GradientStops.Add(new GradientStop(Alpha(Smooth(t)), t * ramp));       // transparente na borda → opaco para dentro
            }
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Alpha(1), 0));
        }

        if (bottom)
        {
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                brush.GradientStops.Add(new GradientStop(Alpha(1 - Smooth(t)), 1 - ramp + t * ramp));   // opaco → transparente na borda
            }
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Alpha(1), 1));
        }

        brush.Freeze();
        return brush;
    }

    // ---- the blurred band (Blur): where the content fades at an edge, a blurred copy of it shows (sharp inside, blurred,
    //      then transparent at the very edge), so what is cut goes out of focus as it fades.
    //
    //      Cheap on purpose: only the two strips are blurred (the band's height plus the blur's reach, never the whole list),
    //      with the box blur (the fastest), and the copies' frames are set only when the size or the band changes.

    private const double StripBlur = 14;

    /// <summary>How much of the blurred copy shows across the band: t = 0 at the edge, 1 where the band ends inside.</summary>
    private static double BlurCurve(double t) => Math.Min(1, 1.6 * Smooth(Math.Min(1, t * 2.2)) * (1 - Smooth(t)));

    private static Brush StripMask(bool top)
    {
        GradientStopCollection stops = new();
        const int steps = 12;
        for (int i = 0; i <= steps; i++)
        {
            double t = i / (double)steps;
            byte alpha = (byte)Math.Round(BlurCurve(t) * 255);
            stops.Add(new GradientStop(Color.FromArgb(alpha, 0, 0, 0), top ? t : 1 - t));
        }
        LinearGradientBrush brush = new(stops, 90);   // top to bottom, in the strip's own height
        brush.Freeze();
        return brush;
    }

    private static readonly Brush TopStripMask = StripMask(top: true), BottomStripMask = StripMask(top: false);

    /// <summary>One blurred strip (top or bottom) over a list.</summary>
    private sealed class GlassStrip : Grid
    {
        private readonly System.Windows.Shapes.Rectangle blurred = new() { IsHitTestVisible = false };
        private readonly VisualBrush copy;
        private readonly bool top;
        private (double W, double H, double Zone) shape;

        public GlassStrip(Visual source, bool top)
        {
            this.top = top;
            IsHitTestVisible = false;
            ClipToBounds = true;
            VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            copy = new VisualBrush(source) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, TileMode = TileMode.None };
            blurred.Fill = copy;
            blurred.Effect = new BlurEffect { Radius = StripBlur, KernelType = KernelType.Box, RenderingBias = RenderingBias.Performance };
            Children.Add(blurred);
            OpacityMask = top ? TopStripMask : BottomStripMask;
        }

        /// <summary>The strip's place: as wide as the list, as high as the band; its copy looks at that part of the list.</summary>
        public void Place(double width, double height, double zone)
        {
            if (shape == (width, height, zone)) return;
            shape = (width, height, zone);
            Height = zone;
            // the blurred copy reaches past the strip by the blur's size, so its edges are not pale
            double pad = StripBlur;
            double y = top ? -pad : height - zone - pad;
            blurred.Margin = new Thickness(0, -pad, 0, -pad);
            blurred.Height = zone + pad * 2;
            copy.Viewbox = new Rect(0, y, Math.Max(1, width), zone + pad * 2);
        }
    }

    /// <summary>The two blurred strips over a list (it takes no clicks).</summary>
    private sealed class GlassBand : Adorner
    {
        private readonly Grid root = new() { IsHitTestVisible = false };
        private readonly GlassStrip upper, lower;

        public GlassBand(UIElement element, Visual source) : base(element)
        {
            IsHitTestVisible = false;
            upper = new GlassStrip(source, top: true);
            lower = new GlassStrip(source, top: false);
            root.Children.Add(upper);
            root.Children.Add(lower);
            AddVisualChild(root);
        }

        public void Show(bool top, bool bottom, double zone, System.Windows.Size size)
        {
            upper.Visibility = top ? Visibility.Visible : Visibility.Collapsed;
            lower.Visibility = bottom ? Visibility.Visible : Visibility.Collapsed;
            if (top) upper.Place(size.Width, size.Height, zone);
            if (bottom) lower.Place(size.Width, size.Height, zone);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => root;

        protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
        {
            root.Arrange(new Rect(AdornedElement.RenderSize));
            return finalSize;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, GlassBand> Bands = new();

    private static void ApplyBlur(UIElement element, Visual? source, int zone, int viewport, bool top, bool bottom)
    {
        bool want = Blur && source != null && (top || bottom) && viewport >= 40 && zone > 0;
        if (!Bands.TryGetValue(element, out GlassBand? band))
        {
            if (!want) return;
            AdornerLayer? layer = AdornerLayer.GetAdornerLayer(element);
            if (layer == null) return;
            band = new GlassBand(element, source!);
            layer.Add(band);
            Bands.Add(element, band);
        }
        if (!want)
        {
            if (band.Visibility != Visibility.Collapsed) band.Visibility = Visibility.Collapsed;
            return;
        }
        if (band.Visibility != Visibility.Visible) band.Visibility = Visibility.Visible;
        band.Show(top, bottom, zone, element.RenderSize);
    }

    /// <summary>What a list draws, without its own fade: its first child (the blurred copy is taken from it).</summary>
    private static Visual? SourceOf(UIElement element) =>
        VisualTreeHelper.GetChildrenCount(element) > 0 ? VisualTreeHelper.GetChild(element, 0) as Visual : null;

    private static void Apply(UIElement element, double viewport, double offset, double max)
    {
        double zone = ZoneFor(viewport);
        bool top = zone > 0 && offset > 1;                    // algo escondido em cima
        bool bottom = zone > 0 && offset < max - 1;           // algo escondido embaixo
        ApplyBlur(element, SourceOf(element), (int)Math.Round(zone), (int)Math.Round(viewport), top, bottom);

        if (viewport < 40 || (!top && !bottom))
        {
            if (element.OpacityMask != null) element.OpacityMask = null;   // nada cortado: sem máscara (sem custo)
            return;
        }

        (int, int, bool, bool) key = ((int)Math.Round(zone), (int)Math.Round(viewport), top, bottom);
        if (!Cache.TryGetValue(key, out Brush? brush))
        {
            if (Cache.Count > 64) Cache.Clear();
            brush = Build(key.Item1, key.Item2, top, bottom);
            Cache[key] = brush;
        }

        if (!ReferenceEquals(element.OpacityMask, brush)) element.OpacityMask = brush;
    }

    /// <summary>Área com ScrollViewer (configurações, biografia, edição de tags, letra sincronizada...).</summary>
    public static void Attach(ScrollViewer viewer)
    {
        void Update() => Apply(viewer, viewer.ViewportHeight > 0 ? viewer.ViewportHeight : viewer.ActualHeight, viewer.VerticalOffset, viewer.ScrollableHeight);

        viewer.ScrollChanged += (_, _) => Update();
        viewer.SizeChanged += (_, _) => Update();
        Changed += Update;
    }

    /// <summary>
    /// A row that scrolls sideways (the home screen's tiles and albums): its left and right edges fade where something is hidden
    /// past them. Not tied to the setting's changes (the rows are made again often): the size is read when the row scrolls.
    /// </summary>
    public static void AttachSideways(ScrollViewer viewer)
    {
        void Update()
        {
            double width = viewer.ActualWidth, size = Math.Min(EffectiveSize * 1.5, width / 4);
            bool left = viewer.HorizontalOffset > 1, right = viewer.HorizontalOffset < viewer.ScrollableWidth - 1;
            if (size <= 0 || width <= 0 || (!left && !right)) { viewer.OpacityMask = null; return; }
            double f = size / width;
            LinearGradientBrush brush = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            brush.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
            brush.GradientStops.Add(new GradientStop(Colors.Black, f));
            brush.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
            brush.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
            brush.Freeze();
            viewer.OpacityMask = brush;
        }

        viewer.ScrollChanged += (_, _) => Update();
        viewer.SizeChanged += (_, _) => Update();
    }

    /// <summary>Grade/lista virtual (álbuns, artistas, faixas, fila).</summary>
    public static void Attach(VirtualGrid grid)
    {
        void Update() => Apply(grid, grid.ActualHeight, grid.ScrollOffset, grid.ScrollMax);

        grid.ViewChanged += Update;
        Changed += Update;
    }
}
