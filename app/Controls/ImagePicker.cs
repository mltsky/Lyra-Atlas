using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>Uma imagem candidata: nome da origem e a foto.</summary>
public sealed record PickerItem(string Label, BitmapSource Image);

/// <summary>
/// Menu modal com fotos para escolher (ex.: a foto de um artista). ←/→ escolhem, A confirma, B cancela.
/// As fotos aparecem no formato escolhido para o artista (círculo, squircle...).
/// </summary>
public sealed class ImagePicker : Grid
{
    private readonly IScreenHost host;
    private readonly Border panel = new();
    private readonly TextBlock titleText = new();
    private readonly StackPanel strip = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock caption = new();
    private readonly List<(Border Frame, ShapedImage? Image)> cells = new();
    private List<PickerItem> items = new();
    private Action<int>? picked;
    private int selected;

    /// <summary>Galeria com banimento: alterna o banimento da imagem escolhida (o comando "banir").</summary>
    public Action<int>? BanToggle { get; set; }
    public Func<int, bool>? IsBanned { get; set; }

    /// <summary>The options button (or the link under the pictures): something else to do, like searching with another name.</summary>
    public Action? MoreOptions { get; set; }
    /// <summary>B closes the gallery and runs this (the menu it was opened from); cleared when it closes.</summary>
    public Action? OnBack { get; set; }
    public string? MoreOptionsText { get; set; }
    private readonly TextBlock moreLink = new() { FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };

    public bool IsOpen { get; private set; }
    public event Action? Closed;

    public ImagePicker(IScreenHost host)
    {
        this.host = host;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0, 0, 0));

        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.Padding = new Thickness(34, 26, 34, 28);
        panel.BorderThickness = new Thickness(1);
        panel.MaxWidth = 1180;

        titleText.FontSize = 26;
        titleText.Margin = new Thickness(0, 0, 0, 18);
        caption.FontSize = 18;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new Thickness(0, 16, 0, 0);

        ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = strip };

        StackPanel stack = new();
        stack.Children.Add(titleText);
        stack.Children.Add(scroller);
        stack.Children.Add(caption);
        stack.Children.Add(moreLink);
        moreLink.MouseLeftButtonUp += (_, _) => RunMore();
        panel.Child = stack;
        Children.Add(panel);
    }

    /// <param name="wide">Candidatas em 16:9 (imagens de fundo) em vez do formato da foto do artista.</param>
    /// <param name="tall">Covers (games, movies): tall boxes showing the whole picture, not the artist shape.</param>
    public void Show(string title, IReadOnlyList<PickerItem> candidates, Action<int> onPicked, int initial = 0, bool wide = false, bool tall = false)
    {
        items = candidates.ToList();
        picked = onPicked;
        selected = Math.Clamp(initial, 0, Math.Max(0, items.Count - 1));
        titleText.Text = title;

        ScreenTheme style = host.Style;
        strip.Children.Clear();
        cells.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            FrameworkElement visual;
            ShapedImage? shaped = null;
            if (wide)
            {
                Border box = new() { Width = 320, Height = 180, CornerRadius = new CornerRadius(8), ClipToBounds = true };
                box.Child = new Image { Source = items[i].Image, Stretch = Stretch.UniformToFill };
                visual = box;
            }
            else if (tall)
            {
                Border box = new() { Width = 180, Height = 260, CornerRadius = new CornerRadius(8), ClipToBounds = true };
                box.Child = new Image { Source = items[i].Image, Stretch = Stretch.Uniform };
                visual = box;
            }
            else
            {
                shaped = new ShapedImage(200, style.ArtistShape) { Source = items[i].Image };
                visual = shaped;
            }

            Border frame = new()
            {
                Child = visual,
                Padding = new Thickness(6),
                Margin = new Thickness(8, 0, 8, 0),
                BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(14),
                Cursor = Cursors.Hand,
            };
            frame.MouseLeftButtonUp += (_, _) =>
            {
                selected = index;
                Confirm();
            };
            strip.Children.Add(frame);
            cells.Add((frame, shaped));
        }

        moreLink.Text = MoreOptionsText ?? "";
        moreLink.Visibility = MoreOptions != null && !string.IsNullOrEmpty(MoreOptionsText) ? Visibility.Visible : Visibility.Collapsed;
        Restyle();
        IsOpen = true;
        Visibility = Visibility.Visible;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        BanToggle = null;
        IsBanned = null;
        MoreOptions = null;
        MoreOptionsText = null;
        OnBack = null;
        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(130));
        fade.Completed += (_, _) => { if (!IsOpen) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpacityProperty, fade);
        Closed?.Invoke();
    }

    private void Restyle()
    {
        ScreenTheme style = host.Style;
        panel.Background = new SolidColorBrush(style.PanelFill);
        panel.BorderBrush = new SolidColorBrush(style.PanelStroke);
        panel.CornerRadius = new CornerRadius(style.Def.PanelRadius);
        titleText.Foreground = style.TextBrush;
        caption.Foreground = style.SecondaryBrush;
        moreLink.Foreground = style.AccentBrush;

        for (int i = 0; i < cells.Count; i++)
            cells[i].Frame.BorderBrush = i == selected ? style.FrameBrush : Brushes.Transparent;

        for (int i = 0; i < cells.Count; i++)
            cells[i].Frame.Opacity = IsBanned?.Invoke(i) == true ? 0.3 : 1;
        bool bannedNow = items.Count > 0 && IsBanned?.Invoke(selected) == true;
        caption.Text = items.Count == 0 ? "" : items[selected].Label + $"   ({selected + 1}/{items.Count})" + (bannedNow ? "   ⊘" : "");
        if (cells.Count > 0) cells[selected].Frame.BringIntoView();
    }

    private void RunMore()
    {
        Action? more = MoreOptions;
        if (more == null) return;
        Close();
        more();
    }

    private void Confirm()
    {
        if (items.Count == 0) { Close(); return; }
        Action<int>? callback = picked;
        int chosen = selected;
        Close();
        callback?.Invoke(chosen);
    }

    public bool HandleAction(InputAction action)
    {
        if (!IsOpen) return false;

        switch (action)
        {
            case InputAction.Left:
                if (items.Count > 0) selected = (selected - 1 + items.Count) % items.Count;
                Restyle();
                break;
            case InputAction.Right:
                if (items.Count > 0) selected = (selected + 1) % items.Count;
                Restyle();
                break;
            case InputAction.Accept:
                Confirm();
                break;
            case InputAction.ToggleBan:
            case InputAction.RemoveItem:
                if (BanToggle != null && items.Count > 0)
                {
                    BanToggle(selected);
                    Restyle();
                }
                break;
            case InputAction.Options:
            case InputAction.TrackOptions:
                RunMore();
                break;
            case InputAction.Back:
                {
                    Action? back = OnBack;
                    Close();
                    back?.Invoke();
                    break;
                }
        }
        return true;
    }
}
