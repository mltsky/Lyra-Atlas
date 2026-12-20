using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>Uma linha do menu de contexto. Com "Value"/"Change" vira um ajuste (←/→ muda); com "Activate" vira uma ação (A executa).</summary>
public sealed class PopupItem
{
    public string Label { get; init; } = "";
    public Func<string>? Value { get; init; }
    public Action<int>? Change { get; init; }
    public Action? Activate { get; init; }

    /// <summary>Se verdadeiro, executar a ação não fecha o menu (ajustes ao vivo, como a ordenação).</summary>
    public bool KeepOpen { get; init; }

    /// <summary>Nota em meios pontos (0 a 10) mostrada com estrelas (meia estrela inclusive) no lugar do valor.</summary>
    public Func<int>? ValueStars { get; init; }

    /// <summary>Se for 0 ou mais, o item é só estrelas (nota em meios pontos) no lugar do texto.</summary>
    public int LabelStars { get; init; } = -1;

    /// <summary>Item "‹ Voltar" de um submenu: o Voltar (círculo/B/Esc) também executa a ação dele, em vez de fechar o menu.</summary>
    public bool IsBack { get; init; }

    /// <summary>Tipo do item ("rating", "favorite", "ban"), para ordenar os itens de favoritos e nota.</summary>
    public string Kind { get; init; } = "";

    /// <summary>Item que abre um submenu (categoria).</summary>
    public bool IsGroup { get; init; }

    /// <summary>A line about the item, shown under the list while it is chosen (a search result's year, platforms, plot...).</summary>
    public string Detail { get; init; } = "";
}

/// <summary>
/// Menu modal no centro da tela (escurece o resto). Serve para opções da letra, ordenação, "adicionar à fila", pular
/// para o artista/álbum e ações da fila. Recebe a entrada enquanto estiver aberto: ↑↓ escolhem, ←→ ajustam, A executa, B fecha.
/// </summary>
public sealed class PopupMenu : Grid
{
    /// <summary>
    /// A menu row's words with each one's first letter capital ("Download The Booklet"), as the TV menus read best. Only
    /// in English: other languages don't capitalize words that way, so their text is left alone. Short joining words stay
    /// as they are, except the first.
    /// </summary>
    private string MenuCase(string text)
    {
        if (host.Loc.Language != "en" || text.Length == 0) return text;
        string[] small = { "a", "an", "the", "to", "of", "in", "on", "at", "by", "for", "and", "or", "as", "its", "it", "this" };
        string[] words = text.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length == 0 || !char.IsLower(w[0])) continue;
            if (i > 0 && small.Contains(w, StringComparer.Ordinal)) continue;
            words[i] = char.ToUpperInvariant(w[0]) + w[1..];
        }
        return string.Join(' ', words);
    }

    private readonly IScreenHost host;
    private readonly Border panel = new();
    private readonly TextBlock titleText = new();
    private readonly Border titleRule = new() { Height = 1, Margin = new Thickness(0, 0, 0, 10), IsHitTestVisible = false };
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly Border blurBack = new() { IsHitTestVisible = false };
    private readonly Border tint = new() { IsHitTestVisible = false };
    private readonly StackPanel stack = new();
    private readonly TextBlock detailText = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 96, TextTrimming = TextTrimming.WordEllipsis, IsHitTestVisible = false };
    private readonly TranslateTransform scale = new(0, 14);   // (it rises in: no zoom)
    private readonly List<(Border Row, TextBlock Label, TextBlock Value)> rows = new();
    private readonly List<(HalfStar[]? Label, HalfStar[]? Value)> starControls = new();
    private List<PopupItem> items = new();
    private int selected;

    public bool IsOpen { get; private set; }

    /// <summary>Disparado quando o menu fecha (por qualquer motivo).</summary>
    public event Action? Closed;

    private readonly bool compact;   // versão pequena, para o mini player

    /// <summary>Elemento de que se tira a foto para o desfoque só do cartão (a tela inteira da janela onde o menu aparece).</summary>
    public Func<FrameworkElement?>? BlurRoot { get; set; }
    private BitmapSourceHolder snapshot = new();
    private sealed class BitmapSourceHolder { public System.Windows.Media.Imaging.BitmapSource? Image; }

    public PopupMenu(IScreenHost host, bool compact = false)
    {
        this.host = host;
        this.compact = compact;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0));
        MouseLeftButtonDown += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this)) Close();   // clique fora do painel fecha
        };

        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.MinWidth = compact ? 290 : 520;
        panel.MaxWidth = compact ? 340 : 780;
        stack.Margin = compact ? new Thickness(16, 14, 16, 16) : new Thickness(30, 24, 30, 26);
        panel.CornerRadius = new CornerRadius(14);
        panel.BorderThickness = new Thickness(1);
        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        panel.RenderTransform = scale;

        titleText.FontSize = compact ? 18 : 26;
        titleText.Margin = new Thickness(0, 0, 0, compact ? 10 : 14);
        titleText.TextTrimming = TextTrimming.CharacterEllipsis;

        scroll.Content = list;
        stack.Children.Add(titleText);
        stack.Children.Add(titleRule);
        stack.Children.Add(scroll);
        detailText.FontSize = compact ? 12.5 : 16;
        detailText.Margin = new Thickness(4, compact ? 8 : 12, 4, 0);
        stack.Children.Add(detailText);
        Grid layers = new();
        layers.Children.Add(blurBack);
        layers.Children.Add(tint);
        layers.Children.Add(stack);
        panel.Child = layers;
        Children.Add(panel);
    }

    // Lembra o item selecionado de cada página enquanto se navega entre submenus (voltar cai no item de onde saiu)
    private readonly Dictionary<string, int> memory = new();
    private bool chaining;
    private string PageKey() => string.Join("\u001f", items.Select(i => i.Label));

    /// <summary>Shows the menu somewhere else instead (the desktop window, while it's the one in use): true when it did.</summary>
    public Func<string, IReadOnlyList<PopupItem>, int, bool>? Redirect { get; set; }

    public void Show(string title, IReadOnlyList<PopupItem> newItems, int initialSelection = 0)
    {
        if (Redirect?.Invoke(title, newItems, initialSelection) == true)
        {
            if (IsOpen) Close();
            return;
        }
        // desfoque só do cartão: a foto é tirada ANTES de o menu aparecer
        bool cardBlur = host.Config.MenuBlur == "card";
        snapshot.Image = cardBlur ? CardBlur.Capture(BlurRoot?.Invoke()) : null;
        blurBack.Background = null;

        if (!chaining) memory.Clear();   // abertura nova (não é ida/volta entre submenus)
        items = newItems.ToList();
        selected = Math.Clamp(initialSelection, 0, Math.Max(0, items.Count - 1));
        if (initialSelection == 0 && chaining && memory.TryGetValue(PageKey(), out int remembered)) selected = Math.Clamp(remembered, 0, Math.Max(0, items.Count - 1));
        if (host.Config.MenuHeader == "off") title = "";   // "sem cabeçalho" vale para todos os menus
        else if (host.Config.MenuHeaderUppercase) title = title.ToUpperInvariant();
        titleText.Text = title;
        bool hasTitle = title.Length > 0;
        titleText.Visibility = titleRule.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;

        list.Children.Clear();
        rows.Clear();
        starControls.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            TextBlock label = new() { FontSize = compact ? 15 : 20, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            TextBlock value = new() { FontSize = compact ? 15 : 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(compact ? 14 : 36, 0, 0, 0) };

            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(label);
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);

            HalfStar[]? labelStars = null, valueStars = null;
            if (items[i].LabelStars >= 0)
            {
                StackPanel panelStars = MakeStars(out labelStars);
                grid.Children.Add(panelStars);
            }
            if (items[i].ValueStars != null)
            {
                StackPanel panelStars = MakeStars(out valueStars);
                panelStars.Margin = new Thickness(compact ? 14 : 36, 0, 0, 0);
                Grid.SetColumn(panelStars, 1);
                grid.Children.Add(panelStars);
            }
            starControls.Add((labelStars, valueStars));

            Border row = new()
            {
                Child = grid,
                Padding = compact ? new Thickness(12, 7, 12, 7) : new Thickness(16, 9, 16, 9),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 2),
            };
            row.MouseLeftButtonUp += (_, _) =>
            {
                selected = index;
                Activate();
            };
            row.MouseMove += (_, e) =>
            {
                if (selected == index || !MouseNav.Hover(e)) return;
                selected = index;
                Restyle();
            };

            list.Children.Add(row);
            rows.Add((row, label, value));
        }

        // Menu comprido: o cartão tem sempre a mesma altura (as linhas rolam)
        int maxRows = compact ? Math.Min(host.Config.MenuMaxRows, 8) : host.Config.MenuMaxRows;
        double rowHeight = compact ? 37 : 48;
        if (host.Config.MenuScroll && items.Count > maxRows) scroll.Height = maxRows * rowHeight;
        else scroll.Height = double.NaN;
        scroll.ScrollToTop();

        Restyle();

        IsOpen = true;
        Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsOpen) return;
            if (cardBlur) CardBlur.Apply(blurBack, snapshot.Image, BlurRoot?.Invoke(), panel);
            RevealSelected();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        scale.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (!chaining) memory.Clear();   // fechou de vez: o próximo menu começa do topo

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(130));
        fade.Completed += (_, _) => { if (!IsOpen) Visibility = Visibility.Collapsed; };
        BeginAnimation(OpacityProperty, fade);
        Closed?.Invoke();
    }

    /// <summary>Cores e textos (também chamado depois de cada ajuste, para mostrar o valor novo).</summary>
    public void Restyle()
    {
        ScreenTheme style = host.Style;
        Color fill = style.PanelFill;
        tint.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(host.Config.MenuCardOpacity, 0.2, 1) * 255), fill.R, fill.G, fill.B));
        panel.Background = Brushes.Transparent;
        panel.BorderBrush = new SolidColorBrush(style.PanelStroke);
        panel.CornerRadius = new CornerRadius(style.Def.PanelRadius);
        double inner = Math.Max(0, style.Def.PanelRadius - 1);
        tint.CornerRadius = new CornerRadius(inner);
        blurBack.CornerRadius = new CornerRadius(inner);
        // o cabeçalho é diferente dos itens: menor, em negrito, na cor de destaque e com uma linha embaixo
        titleText.Foreground = style.AccentBrush;
        titleText.FontWeight = FontWeights.SemiBold;
        titleText.FontSize = compact ? 12.5 : 16;
        titleText.Margin = new Thickness(4, 0, 0, 6);
        titleRule.Background = new SolidColorBrush(Color.FromArgb(0x55, style.Text.R, style.Text.G, style.Text.B));

        for (int i = 0; i < rows.Count; i++)
        {
            (Border row, TextBlock label, TextBlock value) = rows[i];
            PopupItem item = items[i];
            // (each row's words with capital first letters, in English: see MenuCase)
            bool on = i == selected;

            // a label ending in "…" shows the dots at the right, with the value, not in the words themselves
            string text = item.Label;
            bool dots = text.EndsWith("…", StringComparison.Ordinal);
            if (dots) text = text[..^1].TrimEnd();
            label.Text = MenuCase(text);
            label.Foreground = on ? style.TextBrush : style.SecondaryBrush;
            value.Text = item.Value?.Invoke() ?? (dots ? "…" : "");
            value.Foreground = on ? style.AccentBrush : style.SecondaryBrush;
            value.Visibility = item.Value == null && !dots ? Visibility.Collapsed : Visibility.Visible;

            // an item that opens a sub-menu: an arrow always; with the highlight on (Settings › General), also the accent
            // color, bold and a little to the right, like the settings' sub-menus
            bool group = item.IsGroup || (item.Activate != null && value.Text == "›");
            bool marker = group && host.Config.SettingsGroupMarker;
            label.FontWeight = marker ? FontWeights.SemiBold : FontWeights.Normal;
            label.Margin = new Thickness(marker ? 12 : 0, 0, 0, 0);
            if (group)
            {
                if (value.Text.Length == 0 || item.Value == null) value.Text = "›";
                else if (!value.Text.EndsWith('›')) value.Text += "  ›";
                value.Visibility = Visibility.Visible;
                value.Foreground = style.AccentBrush;
                if (marker && !on) label.Foreground = style.AccentBrush;
            }

            (HalfStar[]? labelStars, HalfStar[]? valueStars) = starControls[i];
            Color filled = on ? style.Accent : style.Text, empty = style.Dim;
            if (labelStars != null)
                for (int s = 0; s < 5; s++) labelStars[s].Set(Math.Clamp(item.LabelStars - s * 2, 0, 2), filled, empty);
            if (valueStars != null)
            {
                int halves = item.ValueStars?.Invoke() ?? 0;
                for (int s = 0; s < 5; s++) valueStars[s].Set(Math.Clamp(halves - s * 2, 0, 2), filled, empty);
            }

            style.Mark.Apply(row, null, on, lead: 14, radius: style.Def.RowRadius);
        }
        // the chosen item's line about it (only when some item has one: the card keeps its height while moving)
        bool details = items.Any(i => i.Detail.Length > 0);
        detailText.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        detailText.Text = details && selected < items.Count ? items[selected].Detail : "";
        detailText.Foreground = style.SecondaryBrush;
        detailText.MinHeight = details ? detailText.FontSize * 2.8 : 0;
        RevealSelected();
    }

    private StackPanel MakeStars(out HalfStar[] stars)
    {
        StackPanel panelStars = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stars = new HalfStar[5];
        for (int s = 0; s < 5; s++)
        {
            stars[s] = new HalfStar(compact ? 17 : 22) { Margin = new Thickness(1, 0, 1, 0) };
            panelStars.Children.Add(stars[s]);
        }
        return panelStars;
    }

    private void RevealSelected()
    {
        if (scroll.Height is double h && !double.IsNaN(h) && selected < rows.Count && rows[selected].Row.IsLoaded)
            SmoothScroll.Reveal(scroll, rows[selected].Row, list);
    }

    public string DebugInfo() =>
        $"popup: open={IsOpen} vis={Visibility} items={items.Count} sel={selected} card={panel.ActualWidth:0}x{panel.ActualHeight:0} " +
        $"scrollH={(double.IsNaN(scroll.Height) ? "auto" : scroll.Height.ToString("0"))} viewport={scroll.ViewportHeight:0} extent={scroll.ExtentHeight:0} " +
        $"blur={host.Config.MenuBlur} opacity={host.Config.MenuCardOpacity:0.00}";

    private void Activate()
    {
        PopupItem item = items[selected];
        if (item.Activate != null)
        {
            if (!item.KeepOpen)
            {
                memory[PageKey()] = selected;
                chaining = true;
                Close();   // fecha antes: a ação pode abrir outro menu
                try { item.Activate(); }
                finally { chaining = false; }
                return;
            }
            item.Activate();
        }
        else if (item.Change != null)
        {
            item.Change(1);
        }
        if (IsOpen) Restyle();
    }

    // ---- fast scrolling in long lists (artists, videos...): LB / RB (Page Up / Page Down), or ← → on rows without a
    //      value, jump to the first row of the previous / next letter; the letter shows for a moment

    private bool LongList => items.Count > 14;

    /// <summary>A row's letter: its first letter or digit (after "✓", spaces and symbols), in capitals; # for digits.</summary>
    private static string Initial(PopupItem item)
    {
        foreach (char c in item.Label)
        {
            if (char.IsLetter(c)) return char.ToUpperInvariant(c).ToString();
            if (char.IsDigit(c)) return "#";
        }
        return "";
    }

    private void JumpLetter(int direction)
    {
        bool Jumpable(int i) => !items[i].IsBack && Initial(items[i]).Length > 0;
        string here = Initial(items[selected]);
        int i = selected;
        if (direction > 0)
        {
            // forward: the first row whose letter differs from this one
            do i++; while (i < items.Count && (!Jumpable(i) || Initial(items[i]) == here));
            if (i >= items.Count) return;
        }
        else
        {
            // back: the start of this letter, or (already there) the start of the previous one
            int start = selected;
            while (start > 0 && Jumpable(start - 1) && Initial(items[start - 1]) == here) start--;
            if (start < selected) i = start;
            else
            {
                i = start - 1;
                while (i >= 0 && !Jumpable(i)) i--;
                if (i < 0) return;
                string previous = Initial(items[i]);
                while (i > 0 && Jumpable(i - 1) && Initial(items[i - 1]) == previous) i--;
            }
        }
        selected = Math.Clamp(i, 0, items.Count - 1);
        string letter = Initial(items[selected]);
        if (letter.Length > 0) host.ShowToast(letter);
    }

    /// <summary>Menu modal: consome qualquer ação enquanto aberto.</summary>
    public bool HandleAction(InputAction action)
    {
        if (!IsOpen || items.Count == 0) return IsOpen;

        switch (action)
        {
            case InputAction.Up:
                selected = (selected - 1 + items.Count) % items.Count;
                Restyle();
                break;
            case InputAction.Down:
                selected = (selected + 1) % items.Count;
                Restyle();
                break;
            case InputAction.Left:
                if (items[selected].Change == null && LongList) JumpLetter(-1);   // long lists: ← → jump a letter
                else items[selected].Change?.Invoke(-1);
                Restyle();
                break;
            case InputAction.Right:
                if (items[selected].Change == null && LongList) JumpLetter(1);
                else items[selected].Change?.Invoke(1);
                Restyle();
                break;
            case InputAction.PrevTrack:   // LB / Page Up: the previous letter (or a page up in short lists)
                if (LongList) JumpLetter(-1);
                else selected = 0;
                Restyle();
                break;
            case InputAction.NextTrack:   // RB / Page Down: the next letter
                if (LongList) JumpLetter(1);
                else selected = items.Count - 1;
                Restyle();
                break;
            case InputAction.Accept:
                Activate();
                break;
            case InputAction.Back:
                {
                    PopupItem? back = items.FirstOrDefault(i => i.IsBack);
                    chaining = back != null;
                    Close();
                    try { back?.Activate?.Invoke(); }   // submenu: volta para a página anterior do menu
                    finally { chaining = false; }
                    break;
                }
        }
        return true;
    }
}
