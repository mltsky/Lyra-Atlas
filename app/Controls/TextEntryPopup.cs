using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// Caixa de texto modal com teclado na tela. No controle: direcional move, A digita a tecla, X apaga, Y espaço, LB/RB movem o cursor,
/// Start confirma e B cancela. No teclado: é uma caixa de texto de verdade (digita, cola e funciona com IME para japonês, coreano
/// e chinês); Enter confirma e Esc cancela; ↑↓ também andam pelo teclado da tela.
/// </summary>
public sealed class TextEntryPopup : Grid
{
    private static readonly Dictionary<string, string[]> Layers = new()
    {
        ["abc"] = new[] { "1 2 3 4 5 6 7 8 9 0", "q w e r t y u i o p", "a s d f g h j k l -", "⇧ z x c v b n m , . ⌫", "123 áé ␣ ✕ OK" },
        ["sym"] = new[] { "1 2 3 4 5 6 7 8 9 0", "! @ # $ % & * ( ) /", "_ = + [ ] { } ; : '", "ABC ? \" < > , . \\ ~ ⌫", "abc áé ␣ ✕ OK" },
        ["acc"] = new[] { "á à â ã ä å æ ç é è", "ê ë í ì î ï ñ ó ò ô", "õ ö ø œ ú ù û ü ß ý", "⇧ ÿ ' - , . ¿ ¡ ⌫", "abc 123 ␣ ✕ OK" },
    };

    private static readonly HashSet<string> Special = new() { "⇧", "⌫", "␣", "✕", "OK", "123", "abc", "ABC", "áé" };

    private readonly IScreenHost host;
    private readonly Border panel = new();
    private readonly TextBlock titleText = new();
    private readonly Border inputBox = new();
    private readonly TextBox input = new();
    private readonly StackPanel keyRows = new();
    private readonly StackPanel stack = new();
    private readonly Border blurBack = new() { IsHitTestVisible = false };
    private readonly Border tint = new() { IsHitTestVisible = false };
    private System.Windows.Media.Imaging.BitmapSource? snapshot;

    /// <summary>Elemento fotografado para o desfoque só do cartão.</summary>
    public Func<FrameworkElement?>? BlurRoot { get; set; }
    private readonly WrapPanel guide = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<List<(Border Box, TextBlock Label, string Token)>> keys = new();

    // an optional switch beside the title (Search lyrics ↔ Search music): RT, Tab or a click
    private readonly Grid titleRow = new();
    private readonly Border toggleChip = new() { Cursor = Cursors.Hand, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel toggleInside = new() { Orientation = Orientation.Horizontal };
    private Func<string>? toggleLabel, toggleTitle;
    private Action? toggleRun;

    /// <summary>The switch beside the title for this text box (gone when it closes).</summary>
    public void SetToggle(Func<string> label, Action run, Func<string>? title = null)
    {
        toggleLabel = label;
        toggleRun = run;
        toggleTitle = title;
        RefreshToggle();
    }

    private void RefreshToggle()
    {
        bool on = IsOpen && toggleLabel != null && toggleRun != null;
        toggleChip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        if (toggleTitle != null) titleText.Text = toggleTitle();
        ScreenTheme style = host.Style;
        toggleInside.Children.Clear();
        if (host.HintGlyph(InputAction.SeekForward, compact ? 16 : 22) is FrameworkElement glyph)
        {
            glyph.Margin = new Thickness(0, 0, 6, 0);
            toggleInside.Children.Add(glyph);
        }
        toggleInside.Children.Add(new TextBlock
        {
            Text = toggleLabel!(),
            FontSize = compact ? 12 : 16,
            FontFamily = style.Font,
            Foreground = style.TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
        });
        toggleChip.Child = toggleInside;
        toggleChip.Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(12, 5, 12, 5);
        toggleChip.CornerRadius = new CornerRadius(style.Def.RowRadius);
        toggleChip.BorderThickness = new Thickness(1);
        toggleChip.BorderBrush = style.AccentBrush;
        toggleChip.Background = new SolidColorBrush(Color.FromArgb(0x26, style.Accent.R, style.Accent.G, style.Accent.B));
    }

    private void RunToggle()
    {
        if (!IsOpen || toggleRun == null) return;
        toggleRun();
        RefreshToggle();
        AskSuggestions();   // the other kind of suggestions (the library's names ↔ the lyrics' words)
    }

    // ---- autofill: suggestions above the keys (↑ from the top row reaches them, ← → choose, A takes one; or a click)
    private readonly WrapPanel suggestRow = new() { Visibility = Visibility.Collapsed };
    private readonly List<(Border Box, TextBlock Label, string Word)> chips = new();
    private Action<string, Action<IReadOnlyList<string>>>? suggestProvider;
    private Func<string, string, string>? suggestApply;
    private bool inSuggest;
    private int suggestIndex;

    /// <summary>
    /// Suggestions for what is typed: <paramref name="provider"/> answers (now or later) with up to a few; <paramref name="apply"/>
    /// makes the new text from the text and the suggestion taken. Gone when the box closes.
    /// </summary>
    public void SetSuggestions(Action<string, Action<IReadOnlyList<string>>> provider, Func<string, string, string> apply)
    {
        suggestProvider = provider;
        suggestApply = apply;
        AskSuggestions();
    }

    private void AskSuggestions()
    {
        if (!IsOpen || suggestProvider == null) { ShowSuggestions(Array.Empty<string>()); return; }
        string asked = input.Text;
        suggestProvider(asked, list => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsOpen && input.Text == asked) ShowSuggestions(list);
        })));
    }

    private void ShowSuggestions(IReadOnlyList<string> words)
    {
        suggestRow.Children.Clear();
        chips.Clear();
        foreach (string word in words.Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(compact ? 4 : 7))
        {
            string w = word;
            TextBlock label = new() { Text = w, FontSize = compact ? 12 : 17, FontFamily = host.Style.Font, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = compact ? 150 : 300 };
            Border box = new()
            {
                Child = label,
                Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, compact ? 6 : 10, compact ? 6 : 10),
                CornerRadius = new CornerRadius(host.Style.Def.RowRadius),
                Cursor = Cursors.Hand,
            };
            box.MouseLeftButtonUp += (_, e) => { e.Handled = true; TakeSuggestion(w); };
            suggestRow.Children.Add(box);
            chips.Add((box, label, w));
        }
        suggestRow.Visibility = chips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (chips.Count == 0) inSuggest = false;
        suggestIndex = Math.Clamp(suggestIndex, 0, Math.Max(0, chips.Count - 1));
        UpdateSelection();
    }

    private void TakeSuggestion(string word)
    {
        if (!IsOpen || suggestApply == null) return;
        input.Text = suggestApply(input.Text, word);
        input.CaretIndex = input.Text.Length;
        inSuggest = false;
        UpdateSelection();
    }

    private Action<string>? accepted;
    private Action<string>? changed;
    private Action? cancelled;
    private string layer = "abc";
    private int shiftState;                      // 0 desligado · 1 só a próxima letra · 2 caps lock (fica ligado)
    private bool Upper => shiftState != 0;
    private int row = 1, col;
    private bool suppress;

    private Brush keyFill = Brushes.Transparent, specialFill = Brushes.Transparent, keyText = Brushes.White;
    private Brush selectedFill = Brushes.White, selectedText = Brushes.Black;

    public bool IsOpen { get; private set; }
    public event Action? Closed;

    private readonly bool compact;   // versão pequena, para o mini player (janela de ~400 px)

    public TextEntryPopup(IScreenHost host, bool compact = false)
    {
        this.host = host;
        this.compact = compact;
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0));
        Visibility = Visibility.Collapsed;

        // Caixa de texto sem o visual padrão (sem bordas azuis ao passar o mouse): só o conteúdo
        FrameworkElementFactory content = new(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        input.Template = new ControlTemplate(typeof(TextBox)) { VisualTree = content };
        input.Background = Brushes.Transparent;
        input.BorderThickness = new Thickness(0);
        input.FontSize = compact ? 18 : 28;
        input.Padding = new Thickness(4, 6, 4, 6);
        input.TextChanged += (_, _) =>
        {
            if (!suppress) changed?.Invoke(input.Text);
            AskSuggestions();
        };

        inputBox.Child = input;
        inputBox.BorderThickness = new Thickness(0, 0, 0, 2);
        inputBox.Margin = compact ? new Thickness(0, 8, 0, 10) : new Thickness(0, 14, 0, 18);

        titleText.FontSize = compact ? 15 : 22;
        titleText.VerticalAlignment = VerticalAlignment.Center;
        titleText.Margin = new Thickness(0, 0, compact ? 8 : 16, 0);
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(titleText);
        Grid.SetColumn(toggleChip, 1);
        titleRow.Children.Add(toggleChip);
        toggleChip.MouseLeftButtonUp += (_, e) => { e.Handled = true; RunToggle(); };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Tab && toggleRun != null) { e.Handled = true; RunToggle(); }
        };
        stack.Children.Add(titleRow);
        stack.Children.Add(inputBox);
        stack.Children.Add(suggestRow);
        stack.Children.Add(keyRows);
        stack.Children.Add(guide);

        Grid layers = new();
        layers.Children.Add(blurBack);
        layers.Children.Add(tint);
        layers.Children.Add(stack);
        panel.Child = layers;
        stack.Margin = compact ? new Thickness(12, 12, 12, 12) : new Thickness(34, 26, 34, 26);
        panel.Width = compact ? 352 : 860;
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.BorderThickness = new Thickness(1);
        Children.Add(panel);
    }

    /// <param name="onChanged">Chamado a cada mudança do texto (busca ao vivo). Pode ser null.</param>
    /// <param name="onCancel">Chamado se o usuário cancelar (para desfazer o que a busca ao vivo mostrou).</param>
    /// <summary>Asks somewhere else instead (the desktop window, while it's the one in use): true when it did.</summary>
    public Func<string, string, Action<string>, Action<string>?, Action?, bool>? Redirect { get; set; }

    public void Show(string title, string initial, Action<string> onAccept, Action<string>? onChanged = null, Action? onCancel = null)
    {
        if (Redirect?.Invoke(title, initial, onAccept, onChanged, onCancel) == true) return;
        // desfoque só do cartão: a foto é tirada antes de o teclado aparecer
        snapshot = host.Config.KeyboardBlur == "card" ? CardBlur.Capture(BlurRoot?.Invoke()) : null;
        blurBack.Background = null;

        accepted = onAccept;
        changed = onChanged;
        cancelled = onCancel;
        titleText.Text = title;
        toggleLabel = null;
        toggleTitle = null;
        toggleRun = null;
        toggleChip.Visibility = Visibility.Collapsed;
        suggestProvider = null;
        suggestApply = null;
        inSuggest = false;
        suggestIndex = 0;
        ShowSuggestions(Array.Empty<string>());

        suppress = true;
        input.Text = initial;
        input.CaretIndex = input.Text.Length;
        suppress = false;

        layer = "abc";
        shiftState = 0;
        row = 1;
        col = 0;
        autoShifted = false;
        Restyle();
        BuildKeys();
        AutoShift();
        BuildGuide();

        Visibility = Visibility.Visible;
        IsOpen = true;
        IsHitTestVisible = true;
        BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        });
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsOpen && snapshot != null) CardBlur.Apply(blurBack, snapshot, BlurRoot?.Invoke(), panel);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Keyboard.Focus(input);
            input.CaretIndex = input.Text.Length;
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    // ================================================================ aparência

    private double KeyHeight()
    {
        double h = Math.Clamp(host.Config.KeyboardKeyHeight, 28, 64);
        if (compact) return BottomLayout ? Math.Clamp(h - 8, 26, 40) : 32;
        return BottomLayout ? h : 46;
    }

    /// <summary>How far the popup already reaches past its panel (the mini player: out to the card's edge).</summary>
    public double Bleed { get; set; }

    private bool Flush => compact && host.Config.MiniKeyboardFlush;

    /// <summary>Teclas esticadas na largura toda: layout "bottom" da tela ou o mini encostado nas laterais.</summary>
    private bool BottomLayout => host.Config.KeyboardLayout == "bottom" || Flush;

    public string DebugInfo() =>
        $"keyboard: open={IsOpen} compact={compact} flush={Flush} card={panel.ActualWidth:0}x{panel.ActualHeight:0} margin={panel.Margin.Left:0},{panel.Margin.Bottom:0} " +
        $"keyH={KeyHeight():0} blur={host.Config.KeyboardBlur} opacity={host.Config.KeyboardOpacity:0.00}";

    /// <summary>"center": cartão no meio. "bottom": ocupa a largura da tela, colado na base (as teclas se esticam).</summary>
    private void ApplyLayoutMode()
    {
        if (BottomLayout)
        {
            panel.Width = double.NaN;
            panel.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.VerticalAlignment = VerticalAlignment.Bottom;
            panel.CornerRadius = new CornerRadius(host.Style.Def.PanelRadius, host.Style.Def.PanelRadius, 0, 0);
            stack.Margin = compact ? new Thickness(10, 10, 10, 12) : new Thickness(60, 18, 60, 22);
            // mini encostado: cancela a margem de 18 px do painel e vai até as bordas da janela
            // (flush with the card's edge: the popup itself may already reach it, Bleed; the rest from here)
            double reach = Math.Max(0, 18 - Bleed);
            panel.Margin = Flush ? new Thickness(-reach, 0, -reach, -reach) : new Thickness(0);
            if (Flush) panel.CornerRadius = new CornerRadius(0);
        }
        else
        {
            panel.Width = compact ? 352 : 860;
            panel.HorizontalAlignment = HorizontalAlignment.Center;
            panel.VerticalAlignment = VerticalAlignment.Center;
            panel.CornerRadius = new CornerRadius(host.Style.Def.PanelRadius);
            stack.Margin = compact ? new Thickness(12, 12, 12, 12) : new Thickness(34, 26, 34, 26);
            panel.Margin = new Thickness(0);
        }
        double inner = Math.Max(0, panel.CornerRadius.TopLeft - 1);
        tint.CornerRadius = new CornerRadius(inner, inner, Math.Max(0, panel.CornerRadius.BottomRight - 1), Math.Max(0, panel.CornerRadius.BottomLeft - 1));
        blurBack.CornerRadius = tint.CornerRadius;
    }

    private void Restyle()
    {
        ScreenTheme style = host.Style;
        AppConfig cfg = host.Config;
        panel.Background = Brushes.Transparent;
        // degradê na borda de cima: o fundo do cartão (cor e desfoque) nasce do nada, sem linha de contorno
        Brush? mask = null;
        if (cfg.KeyboardTopFade)
        {
            LinearGradientBrush fadeMask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fadeMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            fadeMask.GradientStops.Add(new GradientStop(Colors.Black, compact ? 0.22 : 0.3));
            fadeMask.Freeze();
            mask = fadeMask;
        }
        tint.OpacityMask = mask;
        blurBack.OpacityMask = mask;
        panel.BorderThickness = cfg.KeyboardTopFade ? new Thickness(0) : new Thickness(1);
        tint.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(cfg.KeyboardOpacity, 0.3, 1) * 255), style.PanelFill.R, style.PanelFill.G, style.PanelFill.B));
        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(cfg.KeyboardDim, 0, 0.95) * 255), 0, 0, 0));
        ApplyLayoutMode();
        panel.BorderBrush = new SolidColorBrush(style.PanelStroke);
        titleText.Foreground = style.SecondaryBrush;
        titleText.FontFamily = style.Font;
        input.FontFamily = style.Font;
        input.Foreground = style.TextBrush;
        input.CaretBrush = style.AccentBrush;
        inputBox.BorderBrush = style.AccentBrush;

        keyFill = cfg.KeyboardKeyBg ? new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) : Brushes.Transparent;
        specialFill = cfg.KeyboardKeyBg ? new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)) : Brushes.Transparent;
        keyText = style.TextBrush;
        selectedFill = style.AccentBrush;
        Color a = style.Accent;
        bool light = (0.299 * a.R + 0.587 * a.G + 0.114 * a.B) > 150;
        selectedText = light ? Brushes.Black : Brushes.White;
    }

    /// <summary>Guia de botões do teclado (substitui o guia geral enquanto ele está aberto).</summary>
    private void BuildGuide()
    {
        guide.Children.Clear();
        guide.Visibility = host.Config.ShowHints ? Visibility.Visible : Visibility.Collapsed;
        guide.Margin = new Thickness(0, compact ? 6 : 14, 0, 0);
        if (!host.Config.ShowHints) return;

        void Add(InputAction? action, string key)
        {
            FrameworkElement? glyph = host.HintGlyph(action, compact ? 18 : 24);
            if (glyph == null) return;
            StackPanel item = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, compact ? 10 : 18, 2) };
            item.Children.Add(glyph);
            item.Children.Add(new TextBlock
            {
                Text = host.Loc[key],
                FontSize = compact ? 11 : 15,
                FontFamily = host.Style.Font,
                Foreground = host.Style.SecondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            });
            guide.Children.Add(item);
        }

        Add(null, "hint.choose");
        Add(InputAction.Accept, "hint.type");
        Add(InputAction.TrackOptions, "hint.backspace");
        Add(InputAction.RemoveItem, "hint.space");
        Add(InputAction.SeekBack, "hint.shift");
        Add(InputAction.RateTrack, "hint.text_start");
        Add(InputAction.ToggleFavorite, "hint.text_end");
        Add(InputAction.Menu, "hint.confirm");
        Add(InputAction.Back, "hint.cancel");
    }

    private void BuildKeys()
    {
        keyRows.Children.Clear();
        keys.Clear();

        string[] rows = Layers[layer];
        row = Math.Clamp(row, 0, rows.Length - 1);

        for (int r = 0; r < rows.Length; r++)
        {
            Panel line = BottomLayout ? new Grid() : new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            List<(Border, TextBlock, string)> rowKeys = new();

            foreach (string token in rows[r].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                bool special = Special.Contains(token);
                string shown = special ? (token == "⇧" && shiftState == 2 ? "⇪" : token) : Upper ? token.ToUpperInvariant() : token;   // ⇪ = caps lock
                TextBlock label = new()
                {
                    Text = shown,
                    FontSize = compact ? 14 : BottomLayout ? Math.Clamp(KeyHeight() * 0.5, 16, 28) : 22,
                    FontFamily = host.Style.Font,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Border box = new()
                {
                    Child = label,
                    Width = compact ? (token == "␣" ? 120 : special ? 36 : 27) : (token == "␣" ? 220 : special ? 84 : 58),
                    Height = KeyHeight(),
                    Margin = new Thickness(compact ? 1.5 : 3),
                    CornerRadius = new CornerRadius(6),
                    Cursor = Cursors.Hand,
                };
                int rr = r, cc = rowKeys.Count;
                box.MouseLeftButtonUp += (_, _) =>
                {
                    row = rr;
                    col = cc;
                    Press(token);
                };
                if (BottomLayout)
                {
                    // as teclas dividem a largura: a barra de espaço e as teclas especiais pesam mais
                    box.Width = double.NaN;
                    ((Grid)line).ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(token == "␣" ? 4.5 : special ? 1.6 : 1, GridUnitType.Star) });
                    Grid.SetColumn(box, rowKeys.Count);
                }
                line.Children.Add(box);
                rowKeys.Add((box, label, token));
            }
            keyRows.Children.Add(line);
            keys.Add(rowKeys);
        }

        col = Math.Clamp(col, 0, keys[row].Count - 1);
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        for (int r = 0; r < keys.Count; r++)
        {
            for (int c = 0; c < keys[r].Count; c++)
            {
                (Border box, TextBlock label, string token) = keys[r][c];
                bool on = r == row && c == col;
                bool active = token == "⇧" && Upper;
                on &= !inSuggest;
                box.Background = on ? selectedFill : active ? host.Style.AccentBrush : Special.Contains(token) ? specialFill : keyFill;
                label.Foreground = on || active ? selectedText : keyText;
            }
        }
        for (int i = 0; i < chips.Count; i++)
        {
            bool on = inSuggest && i == suggestIndex;
            chips[i].Box.Background = on ? selectedFill : specialFill;
            chips[i].Box.BorderThickness = new Thickness(1);
            chips[i].Box.BorderBrush = on ? selectedFill : host.Style.AccentBrush;
            chips[i].Label.Foreground = on ? selectedText : keyText;
        }
    }

    // ================================================================ ações

    /// <summary>Tudo é consumido enquanto o teclado está aberto (é modal).</summary>
    public void HandleAction(InputAction action)
    {
        switch (action)
        {
            // the suggestions, above the top row of keys
            case InputAction.Up when inSuggest: break;
            case InputAction.Down when inSuggest: inSuggest = false; UpdateSelection(); break;
            case InputAction.Left when inSuggest: suggestIndex = (suggestIndex - 1 + chips.Count) % chips.Count; UpdateSelection(); break;
            case InputAction.Right when inSuggest: suggestIndex = (suggestIndex + 1) % chips.Count; UpdateSelection(); break;
            case InputAction.Accept when inSuggest: if (suggestIndex < chips.Count) TakeSuggestion(chips[suggestIndex].Word); break;
            case InputAction.Up when row == 0 && chips.Count > 0: inSuggest = true; UpdateSelection(); break;
            case InputAction.Up: MoveRow(-1); break;
            case InputAction.Down: MoveRow(1); break;
            case InputAction.Left: MoveCol(-1); break;
            case InputAction.Right: MoveCol(1); break;
            case InputAction.Accept: Press(keys[row][col].Token); break;
            case InputAction.Back: Cancel(); break;
            case InputAction.Menu: Confirm(); break;
            case InputAction.TrackOptions: Backspace(); break;            // X / quadrado
            case InputAction.RemoveItem: Insert(" "); break;               // Y / triângulo
            case InputAction.PrevTrack: input.CaretIndex = Math.Max(0, input.CaretIndex - 1); break;    // LB
            case InputAction.SeekBack: CycleShift(); break;                 // LT: maiúscula → caps lock → desliga
            case InputAction.SeekForward: RunToggle(); break;                // RT: the switch beside the title (search lyrics ↔ music)
            case InputAction.NextTrack: input.CaretIndex = Math.Min(input.Text.Length, input.CaretIndex + 1); break;   // RB
            case InputAction.RateTrack: input.CaretIndex = 0; break;                        // L3: início do texto
            case InputAction.ToggleFavorite: input.CaretIndex = input.Text.Length; break;   // R3: fim do texto
        }
    }

    private void MoveRow(int delta)
    {
        int count = keys.Count;
        int target = ((row + delta) % count + count) % count;
        // mantém a posição horizontal aproximada (as linhas têm quantidades diferentes de teclas)
        double ratio = keys[row].Count <= 1 ? 0 : col / (double)(keys[row].Count - 1);
        row = target;
        col = (int)Math.Round(ratio * (keys[row].Count - 1));
        UpdateSelection();
    }

    private void MoveCol(int delta)
    {
        int count = keys[row].Count;
        col = ((col + delta) % count + count) % count;
        UpdateSelection();
    }

    /// <summary>Maiúsculas: 1º aperto = só a próxima letra; 2º = caps lock (continua ligado); 3º = desliga.</summary>
    private void CycleShift()
    {
        shiftState = (shiftState + 1) % 3;
        autoShifted = false;
        BuildKeys();
    }

    private bool autoShifted;

    /// <summary>
    /// Opção "maiúscula nas palavras": a primeira letra de cada palavra (ou só das palavras depois da primeira) já vem
    /// maiúscula; some sozinha se a posição deixar de ser início de palavra.
    /// </summary>
    private void AutoShift()
    {
        string mode = host.Config.KeyboardCapitalize;
        if (mode == "off" || shiftState == 2 || layer != "abc") return;

        string before = input.Text.Substring(0, Math.Min(input.CaretIndex, input.Text.Length));
        bool wordStart = before.Length == 0 ? mode == "words" : before.EndsWith(' ') && before.Trim().Length > 0;
        if (wordStart && shiftState == 0)
        {
            shiftState = 1;
            autoShifted = true;
            BuildKeys();
        }
        else if (!wordStart && autoShifted && shiftState == 1)
        {
            shiftState = 0;
            autoShifted = false;
            BuildKeys();
        }
    }

    private void Press(string token)
    {
        switch (token)
        {
            case "⇧": CycleShift(); break;
            case "⌫": Backspace(); break;
            case "␣": Insert(" "); break;
            case "✕": Cancel(); break;
            case "OK": Confirm(); break;
            case "123": layer = "sym"; BuildKeys(); break;
            case "abc": layer = "abc"; BuildKeys(); break;
            case "ABC": layer = "abc"; shiftState = 1; BuildKeys(); break;
            case "áé": layer = "acc"; BuildKeys(); break;
            default:
                Insert(Upper ? token.ToUpperInvariant() : token);
                if (shiftState == 1)
                {
                    shiftState = 0;   // a maiúscula simples vale só para a próxima letra (o caps lock continua ligado)
                    autoShifted = false;
                    BuildKeys();
                }
                break;
        }
        if (token is not ("⇧" or "✕" or "OK" or "123" or "abc" or "ABC" or "áé")) AutoShift();
    }

    private void Insert(string text)
    {
        int at = input.SelectionLength > 0 ? input.SelectionStart : input.CaretIndex;
        string current = input.Text;
        if (input.SelectionLength > 0) current = current.Remove(input.SelectionStart, input.SelectionLength);
        input.Text = current.Insert(Math.Min(at, current.Length), text);
        input.CaretIndex = Math.Min(at + text.Length, input.Text.Length);
    }

    private void Backspace()
    {
        if (input.SelectionLength > 0)
        {
            int start = input.SelectionStart;
            input.Text = input.Text.Remove(start, input.SelectionLength);
            input.CaretIndex = start;
            return;
        }

        int at = input.CaretIndex;
        if (at <= 0) return;
        input.Text = input.Text.Remove(at - 1, 1);
        input.CaretIndex = at - 1;
    }

    public void Confirm()
    {
        if (!IsOpen) return;
        string text = input.Text.Trim();
        Action<string>? callback = accepted;
        Close();
        callback?.Invoke(text);
    }

    public void Cancel()
    {
        if (!IsOpen) return;
        Action? callback = cancelled;
        Close();
        callback?.Invoke();
    }

    private void Close()
    {
        IsOpen = false;
        IsHitTestVisible = false;
        System.Windows.Media.Animation.DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(140));
        fade.Completed += (_, _) =>
        {
            if (!IsOpen) Visibility = Visibility.Collapsed;
        };
        BeginAnimation(OpacityProperty, fade);
        accepted = null;
        changed = null;
        cancelled = null;
        toggleLabel = null;
        toggleTitle = null;
        toggleRun = null;
        suggestProvider = null;
        suggestApply = null;
        inSuggest = false;
        Keyboard.ClearFocus();
        Window.GetWindow(this)?.Focus();
        Closed?.Invoke();
    }
}
