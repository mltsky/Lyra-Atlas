using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The media server's window (Tools › Media server): whether it runs, its addresses to type in a Subsonic app (a click
/// copies one), how to listen away from home, what plays now, and its settings. The first time, it asks whether the
/// plugin may run its program.
/// </summary>
public sealed class DesktopMediaServer : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 760 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(26, 20, 6, 20) };
    private readonly StackPanel body = new() { Margin = new Thickness(0, 0, 18, 0) };   // (the scroll bar near the card's edge)
    private readonly StackPanel status = new();
    private DeskFloat? floating;   // dragged by its heading, left where it was put
    private MediaServerLink? link;
    private PluginSettingsForm? form;

    public DesktopMediaServer(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Close();
        };
        scroll.Content = body;
        cardBody.Children.Add(scroll);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => card.MaxHeight = Math.Max(380, ActualHeight * 0.9);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    private string L(string key) => host.Loc[key];

    public void Open(MediaServerLink server, DesktopLook current)
    {
        look = current;
        link = server;
        Build();
        if (!IsOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 18);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        }
        Focus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05) Visibility = Visibility.Collapsed;
        };
        card.BeginAnimation(OpacityProperty, away);
    }

    /// <summary>Its state changed: the top part is drawn again (the form keeps what's being typed).</summary>
    public void Refresh()
    {
        if (IsOpen && link != null) PaintStatus();
    }

    private void Build()
    {
        if (link == null) return;
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);

        body.Children.Clear();
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 6) };
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = link.Plugin.Manifest.Name, FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush });
        body.Children.Add(head);
        floating ??= DeskFloat.Make(this, card, host.Config, "server");
        floating.DragBy(head);

        if (!host.SourceAllowed(link.Plugin))
        {
            body.Children.Add(Text(host.Loc.Format("server.allow_explain", link.Plugin.Manifest.Name), 14, look.TextBrush, new Thickness(0, 8, 0, 6)));
            body.Children.Add(Text(link.Plugin.Manifest.Description, 12.5, look.DimBrush, new Thickness(0, 0, 0, 14)));
            WrapPanel allow = new();
            allow.Children.Add(Button(L("source.allow_button"), () =>
            {
                host.AllowSource(link.Plugin);
                host.ApplyServer(link.Plugin);
                Build();
            }, main: true));
            allow.Children.Add(Button(L("tags.cancel"), Close));
            body.Children.Add(allow);
            return;
        }

        body.Children.Add(status);
        PaintStatus();

        body.Children.Add(Heading(L("plugin.settings")));
        form = new PluginSettingsForm(link.Plugin, look, host.Loc);
        body.Children.Add(form.View);
        WrapPanel buttons = new() { Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(Button(L("server.save_restart"), () =>
        {
            if (form == null || link == null) return;
            foreach ((string id, string value) in form.Values)
                if (value != PluginSettings.Get(link.Plugin, id)) PluginSettings.Set(link.Plugin, id, value);
            if (!PluginSettings.Ready(link.Plugin)) host.ShowToast(L("source.fill_in"));
            host.ApplyServer(link.Plugin);
            PaintStatus();
        }, main: true));
        body.Children.Add(buttons);
    }

    private void PaintStatus()
    {
        if (link == null) return;
        status.Children.Clear();
        (Color color, string text) = link.State switch
        {
            "online" => (Color.FromRgb(0x4C, 0xC2, 0x7A), host.ServerStateText(link)),
            "starting" => (Color.FromRgb(0xE3, 0xB3, 0x41), host.ServerStateText(link)),
            "failed" => (Color.FromRgb(0xE0, 0x5A, 0x5A), host.ServerStateText(link)),
            _ => (Color.FromRgb(0x88, 0x88, 0x90), host.ServerStateText(link)),
        };
        StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
        line.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 1, 8, 0) });
        line.Children.Add(new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center });
        status.Children.Add(line);
        if (!link.Online) return;

        // the addresses to type in an app (a click copies)
        status.Children.Add(Heading(L("server.addresses")));
        foreach (string address in host.ServerAddresses(link))
        {
            Border row = new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 4), Background = look.HoverBrush, Cursor = Cursors.Hand };
            DockPanel inside = new();
            TextBlock copy = new() { Text = L("server.copy"), FontSize = 12, FontFamily = look.Font, Foreground = look.AccentBrush, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(copy, Dock.Right);
            inside.Children.Add(copy);
            bool tailscale = address.Contains("//100.", StringComparison.Ordinal);
            inside.Children.Add(new TextBlock
            {
                Text = address + (tailscale ? "   · Tailscale" : ""), FontSize = 14, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Foreground = look.TextBrush,
            });
            row.Child = inside;
            string value = address;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                try { Clipboard.SetText(value); } catch { /* busy */ }
                host.ShowToast(host.Loc.Format("server.copied", value));
            };
            status.Children.Add(row);
        }
        status.Children.Add(Text(host.Loc.Format("server.apps_hint", PluginSettings.Get(link.Plugin, "username")), 12.5, look.DimBrush, new Thickness(0, 6, 0, 4)));
        status.Children.Add(Heading(L("server.away")));
        status.Children.Add(Text(L(link.Anywhere ? "server.away_help_anyone" : "server.away_help_tailscale"), 12.5, look.DimBrush, new Thickness(0, 0, 0, 4)));
        if (link.Songs > 0)
            status.Children.Add(Text(host.Loc.Format("server.serving", link.Songs, link.Albums), 12, look.DimBrush, new Thickness(0, 6, 0, 0)));
    }

    private TextBlock Heading(string text) => new()
    {
        Text = look.Tab(text), FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 12, 0, 8),
    };

    private TextBlock Text(string text, double size, Brush brush, Thickness margin) => new()
    {
        Text = text, FontSize = size, FontFamily = look.Font, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = margin,
    };

    private Border Button(string text, Action run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 2, 8, 2), Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }
}
