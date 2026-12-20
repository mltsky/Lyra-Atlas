using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's equalizer: a frosted card with the preamp and 10 bands as sliders (drag; a double click puts one back
/// at 0), the presets (built in and your own: save the sliders as one, delete yours), the album playing's own preset, and
/// switching presets by album (with a default for the albums without one). The app's own player applies it; with MusicBee
/// the switch turns MusicBee's own equalizer on and off.
/// </summary>
public sealed class DesktopEqualizer : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private DeskFloat? floating;   // dragged by its heading, left where it was put
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 640 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly StackPanel content = new() { Margin = new Thickness(28, 20, 24, 22) };
    private readonly List<EqSlider> sliders = new();
    private TextBox? nameBox;

    public DesktopEqualizer(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = null;   // (it floats: the window behind it stays usable)
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Close();
        };
        cardBody.Children.Add(content);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && nameBox == null) { Close(); e.Handled = true; }
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    private AppConfig C => host.Config;
    private string L(string key) => host.Loc[key];

    public void Open(DesktopLook current)
    {
        look = current;
        nameBox = null;
        Build();
        Visibility = Visibility.Visible;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        // (it rises in, fading: no zoom)
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
    }

    public void Close()
    {
        if (!IsOpen) return;
        host.SaveConfig();
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05) Visibility = Visibility.Collapsed;
        };
        card.BeginAnimation(OpacityProperty, away);
    }

    /// <summary>The preset changed by itself (another album started): the sliders follow.</summary>
    public void Changed()
    {
        if (IsOpen && nameBox == null) Build();
    }

    // ================================================================ drawing

    private void Build()
    {
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);
        content.Children.Clear();
        sliders.Clear();

        // the heading, the switch, ✕
        DockPanel head = new();
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        FrameworkElement onOff = Switch(() => C.EqEnabled, v =>
        {
            C.EqEnabled = v;
            host.ApplyEq();
            Build();
        });
        onOff.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(onOff, Dock.Right);
        head.Children.Add(onOff);
        head.Children.Add(new TextBlock { Text = L("eq.title"), FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(head);
        floating ??= DeskFloat.Make(this, card, host.Config, "eq");
        floating.DragBy(head);

        if (!host.EqBandsWork)
        {
            content.Children.Add(Note(L("eq.musicbee")));
            return;
        }

        // the presets
        WrapPanel presets = new() { Margin = new Thickness(0, 16, 0, 0) };
        string current = C.EqPreset.Length > 0 ? host.EqPresetName(C.EqPreset) : L("eq.custom");
        presets.Children.Add(Label(L("eq.preset")));
        Border pick = Button(current + "  ▾", null);
        pick.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            DeskMenu.Show(pick, look, host.EqPresetKeys.Select(k => new DeskMenu.Item(host.EqPresetName(k) + (k == C.EqPreset ? "  ✓" : ""), () =>
            {
                host.LoadEqPreset(k);
                Build();
            })).ToList());
        };
        presets.Children.Add(pick);
        presets.Children.Add(Button(L("eq.save_as"), AskName));
        if (C.EqUserPresets.ContainsKey(C.EqPreset))
        {
            string mine = C.EqPreset;
            presets.Children.Add(Button(L("eq.delete"), () =>
            {
                host.DeleteEqPreset(mine);
                Build();
            }));
        }
        presets.Children.Add(Button(L("eq.reset"), () =>
        {
            host.LoadEqPreset("flat");
            Build();
        }));
        content.Children.Add(presets);
        if (nameBox != null) content.Children.Add(NameRow());

        // the sliders: the preamp, then the bands
        Grid bands = new() { Margin = new Thickness(0, 18, 0, 4), Opacity = C.EqEnabled ? 1 : 0.5 };
        for (int i = 0; i < 11; i++) bands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 11; i++)
        {
            int band = i - 1;
            double value = band < 0 ? C.EqPreamp : C.EqBands.Length > band ? C.EqBands[band] : 0;
            EqSlider slider = new(look, value, band < 0 ? L("eq.preamp") : EqName(band));
            slider.Changed += v =>
            {
                if (band < 0) C.EqPreamp = v;
                else
                {
                    if (C.EqBands.Length < 10) C.EqBands = C.EqBands.Concat(new double[10 - C.EqBands.Length]).ToArray();
                    C.EqBands[band] = v;
                }
                C.EqPreset = "";   // (changed by hand)
                host.ApplyEq();
            };
            Grid.SetColumn(slider, i);
            bands.Children.Add(slider);
            sliders.Add(slider);
        }
        content.Children.Add(bands);
        // left and right: one bar (a double click centers it)
        DockPanel balanceRow = new() { Margin = new Thickness(0, 6, 0, 0), ToolTip = L("eq.balance_help") };
        TextBlock balanceName = new() { Text = L("eq.balance"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center, Width = 64 };
        DockPanel.SetDock(balanceName, Dock.Left);
        balanceRow.Children.Add(balanceName);
        BalanceSlider balance = new(look, C.AudioBalance, L("eq.left"), L("eq.right"));
        balance.Changed += v =>
        {
            C.AudioBalance = v;
            host.ApplyEq();
        };
        balanceRow.Children.Add(balance);
        content.Children.Add(balanceRow);

        // the album playing's preset, switching by album
        content.Children.Add(new Border { Height = 1, Background = look.DividerBrush, Margin = new Thickness(0, 14, 0, 12) });
        if (host.EqAlbumPlaying is { } album)
        {
            WrapPanel row = new();
            row.Children.Add(Label(host.Loc.Format("eq.this_album", album.Name)));
            string mine = C.EqAlbumPresets.TryGetValue(album.Key, out string? p) ? host.EqPresetName(p) : L("eq.none");
            Border pickAlbum = Button(mine + "  ▾", null);
            pickAlbum.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                List<DeskMenu.Item> items = new() { new(L("eq.none"), () => { host.SetAlbumEqPreset(album.Key, null); Build(); }) };
                if (C.EqPreset.Length > 0)
                    items.Add(new(host.Loc.Format("eq.use_current", host.EqPresetName(C.EqPreset)), () => { host.SetAlbumEqPreset(album.Key, C.EqPreset); Build(); }));
                items.Add(DeskMenu.Item.Line);
                items.AddRange(host.EqPresetKeys.Select(k => new DeskMenu.Item(host.EqPresetName(k), () =>
                {
                    host.SetAlbumEqPreset(album.Key, k);
                    if (C.EqAuto) host.LoadEqPreset(k);
                    Build();
                })));
                DeskMenu.Show(pickAlbum, look, items);
            };
            row.Children.Add(pickAlbum);
            content.Children.Add(row);
        }
        DockPanel auto = new() { Margin = new Thickness(0, 10, 0, 0) };
        FrameworkElement autoSwitch = Switch(() => C.EqAuto, v => C.EqAuto = v);
        DockPanel.SetDock(autoSwitch, Dock.Right);
        auto.Children.Add(autoSwitch);
        StackPanel autoText = new();
        autoText.Children.Add(new TextBlock { Text = L("eq.auto"), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush });
        autoText.Children.Add(new TextBlock { Text = L("eq.auto_help"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap });
        auto.Children.Add(autoText);
        content.Children.Add(auto);
        WrapPanel others = new() { Margin = new Thickness(0, 10, 0, 0) };
        others.Children.Add(Label(L("eq.others")));
        Border pickDefault = Button((C.EqDefaultPreset.Length > 0 ? host.EqPresetName(C.EqDefaultPreset) : L("eq.keep")) + "  ▾", null);
        pickDefault.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            List<DeskMenu.Item> items = new() { new(L("eq.keep"), () => { C.EqDefaultPreset = ""; Build(); }), DeskMenu.Item.Line };
            items.AddRange(host.EqPresetKeys.Select(k => new DeskMenu.Item(host.EqPresetName(k), () => { C.EqDefaultPreset = k; Build(); })));
            DeskMenu.Show(pickDefault, look, items);
        };
        others.Children.Add(pickDefault);
        content.Children.Add(others);
    }

    private static string EqName(int band) => band switch
    {
        0 => "60", 1 => "170", 2 => "310", 3 => "600", 4 => "1k", 5 => "3k", 6 => "6k", 7 => "12k", 8 => "14k", _ => "16k",
    };

    private void AskName()
    {
        nameBox = new TextBox
        {
            FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = look.HoverBrush,
            BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6), MinWidth = 220,
        };
        Build();
        nameBox.Focus();
    }

    private FrameworkElement NameRow()
    {
        WrapPanel row = new() { Margin = new Thickness(0, 10, 0, 0) };
        TextBox box = nameBox!;
        (box.Parent as Panel)?.Children.Remove(box);
        row.Children.Add(Label(L("eq.name")));
        row.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, ClipToBounds = true, Margin = new Thickness(0, 0, 8, 0) });
        void Save()
        {
            string name = box.Text.Trim();
            if (name.Length == 0) return;
            nameBox = null;
            host.SaveEqPreset(name);
            Build();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Save(); e.Handled = true; }
            else if (e.Key == Key.Escape) { nameBox = null; Build(); e.Handled = true; }
        };
        row.Children.Add(Button(L("eq.save"), Save, main: true));
        return row;
    }

    private TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
    };

    private TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0),
    };

    private Border Button(string text, Action? run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 2, 8, 2),
            Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock
            {
                Text = text, FontSize = 13, FontFamily = look.Font,
                Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
            },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        if (run != null) b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    /// <summary>A round switch (as the settings').</summary>
    private FrameworkElement Switch(Func<bool> get, Action<bool> set)
    {
        Border track = new() { Width = 42, Height = 24, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        Border knob = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        track.Child = knob;
        void Paint()
        {
            bool on = get();
            track.Background = on ? look.AccentBrush : look.DividerBrush;
            knob.Background = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.SecondaryBrush;
            knob.Margin = new Thickness(on ? 21 : 3, 0, 0, 0);
        }
        track.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            set(!get());
            Paint();
        };
        Paint();
        return track;
    }
}

/// <summary>One of the equalizer's sliders, upright: −20 to +20 dB, its value above it, its name below; drag it, or the wheel; a double click: 0.</summary>
public sealed class EqSlider : StackPanel
{
    private const double TrackHeight = 150, Range = 12;   // (±12 dB shown: what's useful; the player takes up to ±20)
    private readonly Border fill = new() { Width = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border knob = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock valueText = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Grid area = new() { Height = TrackHeight, Width = 30, Background = Brushes.Transparent, Cursor = Cursors.SizeNS };
    private double value;

    public event Action<double>? Changed;

    public EqSlider(DesktopLook look, double start, string name)
    {
        value = Math.Clamp(start, -Range, Range);
        HorizontalAlignment = HorizontalAlignment.Center;
        valueText.Foreground = look.SecondaryBrush;
        valueText.FontFamily = look.Font;
        Children.Add(valueText);
        area.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = look.DividerBrush, HorizontalAlignment = HorizontalAlignment.Center });
        area.Children.Add(new Border { Height = 1, Width = 14, Background = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });
        fill.Background = look.AccentBrush;
        knob.Background = look.TextBrush;
        area.Children.Add(fill);
        area.Children.Add(knob);
        Children.Add(area);
        Children.Add(new TextBlock { Text = name, FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        area.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Set(0);
                e.Handled = true;
                return;
            }
            area.CaptureMouse();
            SetAt(e.GetPosition(area).Y);
            e.Handled = true;
        };
        area.MouseMove += (_, e) =>
        {
            if (area.IsMouseCaptured) SetAt(e.GetPosition(area).Y);
        };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
        area.MouseWheel += (_, e) =>
        {
            Set(value + (e.Delta > 0 ? 0.5 : -0.5));
            e.Handled = true;
        };
        Paint();
    }

    private void SetAt(double y) => Set(Math.Round((0.5 - y / TrackHeight) * 2 * Range * 2) / 2);   // (half-dB steps)

    private void Set(double v)
    {
        v = Math.Clamp(v, -Range, Range);
        if (Math.Abs(v - value) < 0.01) return;
        value = v;
        Paint();
        Changed?.Invoke(v);
    }

    private void Paint()
    {
        double mid = TrackHeight / 2, y = mid - value / Range * mid;
        knob.Margin = new Thickness(0, y - 7, 0, 0);
        fill.Margin = new Thickness(0, Math.Min(y, mid), 0, 0);
        fill.Height = Math.Abs(y - mid);
        valueText.Text = (value > 0 ? "+" : "") + value.ToString("0.#");
    }
}

/// <summary>The left / right balance: a horizontal bar from left (-100) to right (+100); a double click centers it.</summary>
public sealed class BalanceSlider : Grid
{
    private readonly Border fill = new() { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border knob = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock valueText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Width = 64, TextAlignment = TextAlignment.Right };
    private readonly Grid area = new() { Height = 26, Background = Brushes.Transparent, Cursor = Cursors.SizeWE };
    private readonly string left, right;
    private double value;

    public event Action<double>? Changed;

    public BalanceSlider(DesktopLook look, double start, string leftName, string rightName)
    {
        left = leftName;
        right = rightName;
        value = Math.Clamp(start, -1, 1);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        valueText.Foreground = look.SecondaryBrush;
        valueText.FontFamily = look.Font;
        area.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = look.DividerBrush, VerticalAlignment = VerticalAlignment.Center });
        area.Children.Add(new Border { Width = 1, Height = 14, Background = look.DimBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 });
        fill.Background = look.AccentBrush;
        knob.Background = look.TextBrush;
        area.Children.Add(fill);
        area.Children.Add(knob);
        Children.Add(area);
        SetColumn(valueText, 1);
        Children.Add(valueText);
        area.SizeChanged += (_, _) => Paint();
        area.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Set(0);
                e.Handled = true;
                return;
            }
            area.CaptureMouse();
            SetAt(e.GetPosition(area).X);
            e.Handled = true;
        };
        area.MouseMove += (_, e) =>
        {
            if (area.IsMouseCaptured) SetAt(e.GetPosition(area).X);
        };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
        area.MouseWheel += (_, e) =>
        {
            Set(value + (e.Delta > 0 ? 0.05 : -0.05));
            e.Handled = true;
        };
        Paint();
    }

    private void SetAt(double x)
    {
        double w = Math.Max(1, area.ActualWidth - 14);
        double v = Math.Round(((x - 7) / w * 2 - 1) * 20) / 20;
        Set(Math.Abs(v) < 0.04 ? 0 : v);   // (a little pull to the middle)
    }

    private void Set(double v)
    {
        v = Math.Clamp(Math.Round(v * 100) / 100, -1, 1);
        if (Math.Abs(v - value) < 0.001) return;
        value = v;
        Paint();
        Changed?.Invoke(v);
    }

    private void Paint()
    {
        double w = Math.Max(0, area.ActualWidth - 14), x = (value + 1) / 2 * w;
        knob.Margin = new Thickness(x, 0, 0, 0);
        double mid = w / 2 + 7, at = x + 7;
        fill.Margin = new Thickness(Math.Min(mid, at), 0, 0, 0);
        fill.Width = Math.Abs(at - mid);
        int percent = (int)Math.Round(Math.Abs(value) * 100);
        valueText.Text = percent == 0 ? "0" : (value < 0 ? left : right) + " " + percent;
    }
}
