using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// A janela flutuante do mini player: sem borda, cantos arredondados, sombra, que aparece por cima de tudo como um menu de atalho
/// (como o painel do PS5). Não aparece na barra de tarefas. Atrás do <see cref="MiniPanel"/> fica o fundo (capa desfocada, cores ou artista).
/// </summary>
public sealed class MiniWindow : Window
{
    /// <summary>Espaço transparente em volta do cartão (onde fica a sombra). As coordenadas que o usuário digita são as do CARTÃO visível.</summary>
    public new const double Margin = 16;

    public const double CardWidth = 408;
    public const double CardHeight = 708;

    private readonly Border outer = new();
    private readonly Grid inner = new();
    private readonly TranslateTransform lift = new(0, 14);

    public MiniPanel Panel { get; }

    public MiniWindow(IScreenHost host)
    {
        Title = "HTPC Player — mini";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FocusVisualStyle = null;
        Width = CardWidth + Margin * 2;
        Height = CardHeight + Margin * 2;

        Panel = new MiniPanel(host);
        Panel.Margin = new Thickness(18);

        // O fundo ocupa o cartão inteiro (com os cantos arredondados); o painel fica por cima, com margem
        inner.Children.Add(Panel.Backdrop);
        inner.Children.Add(Panel);
        inner.SizeChanged += (_, _) => CellHelper.RoundClip(inner, 21);

        outer.Margin = new Thickness(Margin);
        outer.CornerRadius = new CornerRadius(22);
        outer.BorderThickness = new Thickness(1);
        outer.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black };
        outer.RenderTransform = lift;
        outer.Child = inner;
        Content = outer;

        Panel.StyleChanged += style =>
        {
            Color fill = style.PanelFill;
            outer.Background = new SolidColorBrush(Color.FromArgb(0xF2, fill.R, fill.G, fill.B));
            outer.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        };
    }

    /// <summary>Muda o tamanho de tudo (cartão e conteúdo) e o da janela.</summary>
    public void SetScale(double scale)
    {
        scale = Math.Clamp(scale, 0.4, 3);
        outer.LayoutTransform = Math.Abs(scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);
        Width = Math.Round(CardWidth * scale) + Margin * 2;
        Height = Math.Round(CardHeight * scale) + Margin * 2;
    }

    /// <summary>Aparece com um fade e uma subida suave (a janela já foi posicionada).</summary>
    public void PopIn()
    {
        int ms = Panel.Ms(260);
        BeginAnimation(OpacityProperty, null);
        lift.BeginAnimation(TranslateTransform.YProperty, null);

        if (ms <= 0)
        {
            Opacity = 1;
            lift.Y = 0;
            return;
        }

        Opacity = 0;
        lift.Y = 18;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)));
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(ms * 1.2))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>Some com um fade e uma leve descida; chama <paramref name="done"/> no fim (aí a janela é escondida).</summary>
    public void PopOut(Action done)
    {
        int ms = Panel.Ms(180);
        if (ms <= 0)
        {
            done();
            return;
        }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(ms));
        fade.Completed += (_, _) => done();
        BeginAnimation(OpacityProperty, fade);
        lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 14, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        });
    }
}
