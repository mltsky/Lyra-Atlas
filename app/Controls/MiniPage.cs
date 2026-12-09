using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>Uma opção do mini player (aparece em Configurações → Mini player e na página de configurações do próprio mini).</summary>
public sealed record MiniSetting(string LabelKey, Func<string> Value, Action<int>? Change, Action? Activate, string Group = "look");

/// <summary>Pedido para abrir a biblioteca do mini player já numa aba, com um texto de busca e/ou com a caixa de busca aberta.</summary>
public sealed record MiniLibraryRequest(int? Tab, string? Query, bool OpenSearch);

public enum MiniPageId { NowPlaying, Menu, Library, Queue, Bio, Settings, Video, Movies, VideoLibrary, Lyrics }

/// <summary>Uma "tela" do mini player. Todas ficam empilhadas dentro do painel; só a atual aparece.</summary>
public abstract class MiniPage : Grid
{
    protected IScreenHost Host { get; }
    protected MiniPanel Shell { get; }

    /// <summary>Deslocamento usado nas animações de entrada e saída da página.</summary>
    public TranslateTransform Shift { get; } = new();

    protected MiniPage(IScreenHost host, MiniPanel shell)
    {
        Host = host;
        Shell = shell;
        RenderTransform = Shift;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
    }

    /// <summary>Chave do texto do cabeçalho.</summary>
    public abstract string TitleKey { get; }

    public virtual void OnEnter(object? argument) { }
    public virtual void OnLeave() { }

    /// <summary>true = a ação foi tratada aqui.</summary>
    public virtual bool HandleAction(InputAction action) => false;

    public virtual void Restyle() { }

    /// <summary>Quatro vezes por segundo, só enquanto a página aparece.</summary>
    public virtual void Tick() { }

    /// <summary>Linhas de diagnóstico (posições, tamanhos, valores) para a tela de depuração do mini (F9).</summary>
    public virtual string DebugInfo() => "";

    protected static string Box(FrameworkElement e, FrameworkElement relativeTo)
    {
        try
        {
            Rect r = e.TransformToAncestor(relativeTo).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            return $"x{r.X:0} y{r.Y:0} {r.Width:0}x{r.Height:0} vis={e.Visibility.ToString()[0]} op={e.Opacity:0.00}";
        }
        catch { return $"{e.ActualWidth:0}x{e.ActualHeight:0} (sem layout) vis={e.Visibility.ToString()[0]} op={e.Opacity:0.00}"; }
    }
}

/// <summary>Animações suaves do mini player. Todas aceitam duração 0 (animações desligadas): aí o valor final é aplicado na hora.</summary>
public static class MiniMotion
{
    private static EasingFunctionBase Ease(EasingMode mode = EasingMode.EaseOut) => new CubicEase { EasingMode = mode };

    /// <summary>Muda a opacidade com suavidade. (Sempre limpa a animação anterior: uma animação terminada "segura" o valor.)</summary>
    public static void Fade(UIElement element, double to, int ms, double? from = null, Action? done = null, int delay = 0)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (from is double start) element.Opacity = start;
        if (ms <= 0)
        {
            element.Opacity = to;
            done?.Invoke();
            return;
        }

        DoubleAnimation animation = new(to, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = Ease(),
        };
        if (done != null) animation.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>Desliza um elemento (pela sua TranslateTransform) de um ponto a outro.</summary>
    public static void Slide(TranslateTransform transform, bool vertical, double from, double to, int ms, int delay = 0, EasingMode mode = EasingMode.EaseOut)
    {
        DependencyProperty property = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        transform.BeginAnimation(property, null);
        transform.SetValue(property, from);
        if (ms <= 0)
        {
            transform.SetValue(property, to);
            return;
        }

        transform.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = Ease(mode),
        });
    }

    private static ScaleTransform ScaleOf(FrameworkElement element)
    {
        if (element.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            element.RenderTransform = scale;
            element.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        return scale;
    }

    /// <summary>"Pulo" de atenção (botão apertado): cresce e volta com um leve ricochete.</summary>
    public static void Pop(FrameworkElement element, int ms, double peak = 1.18)
    {
        if (ms <= 0) return;
        ScaleTransform scale = ScaleOf(element);
        DoubleAnimation animation = new(peak, 1.0, TimeSpan.FromMilliseconds(ms * 1.4))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <summary>Vai suavemente a uma escala (ex.: o item selecionado cresce um pouco).</summary>
    public static void ScaleTo(FrameworkElement element, double to, int ms)
    {
        ScaleTransform scale = ScaleOf(element);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        if (ms <= 0)
        {
            scale.ScaleX = scale.ScaleY = to;
            return;
        }

        DoubleAnimation animation = new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease() };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }
}
