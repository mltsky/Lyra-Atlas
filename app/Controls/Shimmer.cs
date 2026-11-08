using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>Um reflexo de luz que atravessa um texto de tempos em tempos (usado no título da faixa nos temas elegantes).</summary>
public static class Shimmer
{
    public static void Apply(TextBlock text, Color baseColor, Color highlight, double sweepSeconds = 2.4, double pauseSeconds = 5.0)
    {
        LinearGradientBrush brush = new()
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            SpreadMethod = GradientSpreadMethod.Pad,
        };
        brush.GradientStops.Add(new GradientStop(baseColor, 0.0));
        brush.GradientStops.Add(new GradientStop(baseColor, 0.38));
        brush.GradientStops.Add(new GradientStop(highlight, 0.50));
        brush.GradientStops.Add(new GradientStop(baseColor, 0.62));
        brush.GradientStops.Add(new GradientStop(baseColor, 1.0));

        TranslateTransform shift = new(-1.3, 0);
        brush.RelativeTransform = shift;

        // Atravessa o texto, descansa e repete
        DoubleAnimationUsingKeyFrames animation = new() { RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(-1.3, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(sweepSeconds)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(sweepSeconds + pauseSeconds))));
        shift.BeginAnimation(TranslateTransform.XProperty, animation);

        text.Foreground = brush;
    }

    /// <summary>Volta a cor normal (herdada da janela).</summary>
    public static void Remove(TextBlock text)
    {
        if (text.Foreground is LinearGradientBrush { RelativeTransform: TranslateTransform shift })
            shift.BeginAnimation(TranslateTransform.XProperty, null);
        text.ClearValue(TextBlock.ForegroundProperty);
    }
}
