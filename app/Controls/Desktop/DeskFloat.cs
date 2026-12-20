using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Makes one of the big cards float: the settings, the tag editor, the lyrics editor, the equalizer and the genre
/// manager. The window behind the card stays usable (the card's layer no longer takes the mouse), a click away no longer
/// closes it, it is dragged by its heading, and it opens again where it was last left. Esc and its own ✕ still close it.
/// </summary>
public sealed class DeskFloat
{
    private readonly Panel layer;
    private readonly FrameworkElement card;
    private readonly Grid wrap = new();   // what is actually moved (see below)
    private readonly AppConfig config;
    private readonly string key;
    private readonly TranslateTransform spot = new();
    private bool dragging;
    private Point from;
    private FrameworkElement? held;

    // every card made (kept weakly: a card closed and forgotten goes away by itself), for the "center all" shortcut
    private static readonly List<WeakReference<DeskFloat>> made = new();

    /// <summary>Every card that is open goes back to the middle of the window (Ctrl+Shift+C). True when there was one.</summary>
    public static bool CenterAll()
    {
        bool any = false;
        made.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (WeakReference<DeskFloat> w in made.ToList())
            if (w.TryGetTarget(out DeskFloat? f) && f.layer.IsVisible && f.layer.ActualWidth > 0) { f.Middle(); any = true; }
        return any;
    }

    private DeskFloat(Panel layer, FrameworkElement card, AppConfig config, string key)
    {
        made.Add(new WeakReference<DeskFloat>(this));
        this.layer = layer;
        this.card = card;
        this.config = config;
        this.key = key;
        // only the card takes the mouse now: a click on the library behind it reaches the library
        layer.Background = null;
        // the card itself cannot carry the moving: every panel sets its own RenderTransform when it opens (the card rises
        // in), which would throw ours away. So the card is wrapped, and the wrapper is what moves.
        wrap.RenderTransform = spot;
        if (!Wrapped()) card.Loaded += (_, _) => Wrapped();   // (the card may not be in the panel yet when this is set up)
        if (config.DesktopPanelSpots.TryGetValue(key, out string? saved) && saved.Split(',') is { Length: 2 } parts
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
        {
            spot.X = x;
            spot.Y = y;
        }
        layer.SizeChanged += (_, _) => Keep();
        wrap.SizeChanged += (_, _) => Keep();
    }

    /// <summary>The card put inside the wrapper that moves. True once it is done (or already was).</summary>
    private bool Wrapped()
    {
        if (card.Parent is Grid already && ReferenceEquals(already, wrap)) return true;
        if (card.Parent is not Panel holder) return false;
        int at = holder.Children.IndexOf(card);
        holder.Children.RemoveAt(at);
        wrap.HorizontalAlignment = card.HorizontalAlignment;
        wrap.VerticalAlignment = card.VerticalAlignment;
        wrap.Children.Add(card);
        holder.Children.Insert(at, wrap);
        return true;
    }

    /// <summary>Makes the card float. Call DragBy for the heading it is dragged by (again when that is built anew).</summary>
    public static DeskFloat Make(Panel layer, FrameworkElement card, AppConfig config, string key) => new(layer, card, config, key);

    /// <summary>The card is dragged by this (its heading). A click on a button or in a text box there still does its own work.</summary>
    public void DragBy(FrameworkElement handle)
    {
        if (ReferenceEquals(held, handle)) return;
        if (held != null)
        {
            held.PreviewMouseLeftButtonDown -= Down;
            held.PreviewMouseMove -= Move;
            held.PreviewMouseLeftButtonUp -= Up;
        }
        held = handle;
        // a panel with no background of its own gets no mouse where it is empty: the heading needs to feel the drag
        if (handle is Panel { Background: null } empty) empty.Background = Brushes.Transparent;
        handle.Cursor = Cursors.SizeAll;   // it says, on hover, that the card can be moved
        handle.PreviewMouseLeftButtonDown += Down;
        handle.PreviewMouseMove += Move;
        handle.PreviewMouseLeftButtonUp += Up;
    }

    /// <summary>Back to the middle of the window (the panel's own menu, or a window too small for where it was).</summary>
    public void Middle()
    {
        spot.X = 0;
        spot.Y = 0;
        config.DesktopPanelSpots.Remove(key);
    }

    private void Down(object sender, MouseButtonEventArgs e)
    {
        if (held == null || Interactive(e.OriginalSource as DependencyObject)) return;
        from = e.GetPosition(layer);
        dragging = held.CaptureMouse();
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        Point now = e.GetPosition(layer);
        spot.X += now.X - from.X;
        spot.Y += now.Y - from.Y;
        from = now;
        Keep();
    }

    private void Up(object sender, MouseButtonEventArgs e)
    {
        if (!dragging || held == null) return;
        dragging = false;
        held.ReleaseMouseCapture();
        config.DesktopPanelSpots[key] = string.Create(CultureInfo.InvariantCulture, $"{spot.X:0.#},{spot.Y:0.#}");
    }

    /// <summary>A button, a switch or a text box in the heading does its own work instead of moving the card.</summary>
    private static bool Interactive(DependencyObject? from)
    {
        // only the real controls: a card or a row with a hand cursor is still a place to grab the card by
        for (DependencyObject? at = from; at is Visual; at = VisualTreeHelper.GetParent(at))
            if (at is TextBoxBase or ButtonBase or DeskButton or Slider or ComboBox) return true;
        return false;
    }

    /// <summary>The card never leaves the window at all (not even partly).</summary>
    public bool FitInside { get; set; }

    /// <summary>Never off the window: at least a corner of the card stays inside it.</summary>
    private void Keep()
    {
        if (FitInside)
        {
            // a big card stays wholly inside the window (a spot saved for a smaller card must not push it off)
            spot.X = Math.Clamp(spot.X, -Math.Max(0, (layer.ActualWidth - wrap.ActualWidth) / 2), Math.Max(0, (layer.ActualWidth - wrap.ActualWidth) / 2));
            spot.Y = Math.Clamp(spot.Y, -Math.Max(0, (layer.ActualHeight - wrap.ActualHeight) / 2), Math.Max(0, (layer.ActualHeight - wrap.ActualHeight) / 2));
            return;
        }
        double room = Math.Max(0, (layer.ActualWidth - wrap.ActualWidth) / 2 + wrap.ActualWidth / 2 - 80);
        double roomY = Math.Max(0, (layer.ActualHeight - wrap.ActualHeight) / 2 + wrap.ActualHeight / 2 - 60);
        spot.X = Math.Clamp(spot.X, -room, room);
        spot.Y = Math.Clamp(spot.Y, -roomY, roomY);
    }
}
