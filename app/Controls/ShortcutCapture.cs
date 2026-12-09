using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>
/// Setting a shortcut by pressing it: a small card that waits for keys with a modifier (Ctrl+Alt+Space, Win+Shift+F9…).
/// Esc cancels, Backspace / Delete turns the shortcut off.
/// </summary>
public sealed class ShortcutCapture : Window
{
    private readonly TextBlock shown = new();
    private readonly Action<string> done;
    private bool finished;

    private ShortcutCapture(string title, string current, string hint, Action<string> done)
    {
        this.done = done;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        StackPanel inside = new() { Margin = new Thickness(26, 20, 26, 20), MinWidth = 340 };
        inside.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        shown.Text = string.IsNullOrEmpty(current) ? "—" : current;
        shown.FontSize = 26;
        shown.Margin = new Thickness(0, 14, 0, 12);
        shown.Foreground = Brushes.White;
        shown.HorizontalAlignment = HorizontalAlignment.Center;
        inside.Children.Add(shown);
        inside.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center });
        Content = new Border
        {
            Child = inside, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x18, 0x19, 0x1E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
        };
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Finish(null);
        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            Activate();
            Focus();
        };
    }

    /// <summary>Asks for a shortcut; <paramref name="done"/> gets it ("" for off), and isn't called when cancelled.</summary>
    public static void Ask(string title, string current, string hint, Action<string> done) =>
        new ShortcutCapture(title, current, hint, done).Show();

    private void OnKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { Finish(null); return; }
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None) { Finish(""); return; }
        ModifierKeys mods = Keyboard.Modifiers;
        bool win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
        List<string> parts = new();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (win) parts.Add("Win");
        bool modifierOnly = key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
        if (modifierOnly)
        {
            shown.Text = parts.Count > 0 ? string.Join("+", parts) + "+…" : "—";
            return;
        }
        string name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.Space => "Space",
            Key.OemPlus => "Plus",
            Key.OemMinus => "Minus",
            _ => key.ToString(),
        };
        parts.Add(name);
        string text = string.Join("+", parts);
        shown.Text = text;
        // (a plain key alone would take that key from every app: a modifier is needed, except for F keys)
        bool fKey = key is >= Key.F1 and <= Key.F24;
        if (parts.Count > 1 || fKey) Finish(text);
    }

    private void Finish(string? result)
    {
        if (finished) return;
        finished = true;
        if (result != null) done(result);
        Close();
    }
}
