using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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

    /// <summary>Tamanho máximo do esmaecimento em pixels (0 se desligado).</summary>
    public static double EffectiveSize => Enabled ? Size : 0;

    /// <summary>Disparado quando as opções mudam, para tudo que tem esmaecimento se atualizar.</summary>
    public static event Action? Changed;

    public static void Configure(bool enabled, double size)
    {
        Enabled = enabled;
        Size = Math.Clamp(size, 8, 160);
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

    private static void Apply(UIElement element, double viewport, double offset, double max)
    {
        double zone = ZoneFor(viewport);
        bool top = zone > 0 && offset > 1;                    // algo escondido em cima
        bool bottom = zone > 0 && offset < max - 1;           // algo escondido embaixo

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

    /// <summary>Grade/lista virtual (álbuns, artistas, faixas, fila).</summary>
    public static void Attach(VirtualGrid grid)
    {
        void Update() => Apply(grid, grid.ActualHeight, grid.ScrollOffset, grid.ScrollMax);

        grid.ViewChanged += Update;
        Changed += Update;
    }
}
