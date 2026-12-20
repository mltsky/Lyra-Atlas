using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using HtpcPlayer.Core;
using HtpcPlayer.Lyrics;

namespace HtpcPlayer.Controls;

public enum LyricsStyle { Scroll, Focus }

/// <summary>
/// Mostra a letra. Estilos:
///  • Scroll: lista com a linha atual centralizada e destacada (e palavra a palavra, no LRC enhanced).
///  • Focus: estilo BlackPlayer: só a linha atual grande, com a anterior e a próxima esmaecidas.
/// Letras sem tempo usam a mesma lista, rolando em proporção ao andamento da música e também à mão (ScrollBy).
///
/// Posicionamento: a posição de cada linha é CALCULADA (soma das alturas medidas), sem forçar um layout
/// completo da janela. Quando o painel muda de tamanho (ex.: volume e estrelas deslizando para fora), a linha
/// atual é recolocada na hora, sem animação, então ela nunca "escorrega" do centro.
///
/// Esmaecimento nas bordas: cada linha recebe a PRÓPRIA opacidade conforme onde ela está na área visível.
/// (Uma OpacityMask não serve aqui: o WPF a posiciona pelos limites de TUDO o que está dentro do elemento,
/// inclusive a lista alta que rola, então a máscara andava junto com a letra e a área visível sumia.)
/// </summary>
public sealed class LyricsView : Grid
{
    private const double CenterFraction = 0.40;   // a linha atual fica um pouco acima do meio: mostra mais das próximas

    private LyricsDoc? doc;
    private string? message;
    private LyricsStyle style = LyricsStyle.Scroll;
    private double fontSize = 30;
    private FontFamily fontFamily = new("Segoe UI");
    private Brush textBrush = Brushes.White;
    private Brush dimBrush = Brushes.Gray;
    private Brush accentBrush = Brushes.White;
    private TextAlignment alignment = TextAlignment.Left;
    private bool configured;
    private bool italic;
    private bool boldCurrent;
    private FontFamily boldFamily = new("Segoe UI");

    private readonly Grid scrollHost = new() { ClipToBounds = true };
    private readonly StackPanel linePanel = new() { VerticalAlignment = VerticalAlignment.Top };

    // A lista alta mora dentro de um Canvas. Num Grid, o WPF dava à lista uma "fatia" com a altura da área visível e
    // CORTAVA tudo que passasse dela, no sistema de coordenadas da própria lista; como a rolagem é uma
    // RenderTransform, o corte andava junto com o texto e só as primeiras ~8 linhas podiam aparecer. O Canvas dá
    // aos filhos o tamanho natural inteiro (e não corta); quem limita a área visível é o scrollHost (ClipToBounds).
    private readonly Canvas listCanvas = new();
    private readonly TranslateTransform panelShift = new();
    private readonly StackPanel focusHost = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock prevBlock = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBlock curBlock = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 14) };
    private readonly TextBlock nextBlock = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBlock messageBlock = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private readonly List<TextBlock> blocks = new();
    private List<Run> activeRuns = new();
    private List<LyricsWord>? activeWords;
    private int currentIndex = -2;
    private double lastPositionMs;
    private bool needsPlace = true;

    private double[] lineOffsets = Array.Empty<double>();
    private double[] lineHeights = Array.Empty<double>();
    private double measuredWidth = -1;

    private double shiftTarget;                          // onde a lista deve estar (Y), já no fim da animação
    private double lastProgress;                         // andamento da música (letra sem tempo)
    private DateTime manualUntil = DateTime.MinValue;    // enquanto for futuro, a letra sem tempo não segue a música

    /// <summary>Estado interno para o painel de diagnóstico (F9).</summary>
    public string DebugInfo()
    {
        int visible = blocks.Count(b => b.Opacity > 0.05);
        double zone = Math.Clamp(ActualHeight * 0.20, 14, 40);
        string current = doc != null && currentIndex >= 0 && currentIndex < doc.Lines.Count ? doc.Lines[currentIndex].Text : "";
        if (current.Length > 34) current = current[..34] + "…";
        return $"lyrics: lines={blocks.Count} idx={currentIndex} shift={shiftTarget:0} placed={!needsPlace} " +
               $"visibleLines={visible} fadeZone={zone:0}px style={style} unsynced={IsUnsynced} " +
               $"canvas={listCanvas.Children.Count} panelH={linePanel.ActualHeight:0}\ncurrent: \"{current}\"";
    }

    /// <summary>True quando a letra atual não tem tempos (pode rolar manualmente).</summary>
    /// <summary>Clique numa linha de uma letra com tempos (índice da linha): o player pula para ela.</summary>
    public event Action<int>? LineClicked;

    public bool IsUnsynced => doc != null && doc.Lines.Count > 0 && !doc.IsSynced;

    public LyricsView()
    {
        ClipToBounds = true;
        linePanel.RenderTransform = panelShift;

        focusHost.Children.Add(prevBlock);
        focusHost.Children.Add(curBlock);
        focusHost.Children.Add(nextBlock);

        // estilo "foco": clicar na linha de cima ou de baixo pula para ela
        prevBlock.Cursor = System.Windows.Input.Cursors.Hand;
        nextBlock.Cursor = System.Windows.Input.Cursors.Hand;
        prevBlock.MouseLeftButtonUp += (_, _) =>
        {
            if (doc is { IsSynced: true } && currentIndex - 1 >= 0) LineClicked?.Invoke(currentIndex - 1);
        };
        nextBlock.MouseLeftButtonUp += (_, _) =>
        {
            if (doc is { IsSynced: true } && currentIndex + 1 < doc.Lines.Count) LineClicked?.Invoke(currentIndex + 1);
        };

        Children.Add(scrollHost);
        Children.Add(focusHost);
        Children.Add(messageBlock);

        SizeChanged += (_, e) =>
        {
            linePanel.Width = Math.Max(1, e.NewSize.Width);   // no Canvas a largura precisa ser explícita (para o texto quebrar linha)
            if (e.WidthChanged) measuredWidth = -1;
            if (blocks.Count > 0) PlaceNow(animate: false);
        };
    }

    // ------------------------------------------------------------ configuração

    /// <summary>Só reconstrói a lista se algo que muda o layout mudou; trocar só as cores apenas repinta.</summary>
    public void Configure(LyricsStyle newStyle, double size, FontFamily family, Brush text, Brush dim, Brush accent, TextAlignment align,
        bool useItalic = false, bool useBoldCurrent = false)
    {
        bool layoutChanged = !configured || newStyle != style || Math.Abs(size - fontSize) > 0.01
                             || family.Source != fontFamily.Source || align != alignment
                             || useItalic != italic || useBoldCurrent != boldCurrent;

        style = newStyle;
        fontSize = size;
        fontFamily = family;
        textBrush = text;
        dimBrush = dim;
        accentBrush = accent;
        alignment = align;
        italic = useItalic;
        boldCurrent = useBoldCurrent;
        configured = true;

        // Famílias "Light" não têm negrito de verdade: a linha atual usa a família normal (ex.: "Segoe UI Light" -> "Segoe UI").
        string source = family.Source;
        boldFamily = source.Contains(" Light", StringComparison.OrdinalIgnoreCase)
            ? new FontFamily(source.Replace(" Light", "", StringComparison.OrdinalIgnoreCase))
            : family;

        FontStyle fontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
        foreach (TextBlock tb in new[] { messageBlock, prevBlock, curBlock, nextBlock })
        {
            tb.FontFamily = family;
            tb.FontStyle = fontStyle;
        }

        messageBlock.FontSize = size * 0.7;
        messageBlock.Foreground = dim;
        messageBlock.TextAlignment = align;

        prevBlock.TextAlignment = align;     // a letra de uma linha segue o alinhamento escolhido (antes era sempre centralizada)
        curBlock.TextAlignment = align;
        nextBlock.TextAlignment = align;

        prevBlock.FontSize = size * 0.62;
        prevBlock.Foreground = dim;
        nextBlock.FontSize = size * 0.62;
        nextBlock.Foreground = dim;

        curBlock.FontSize = size * 1.1;
        curBlock.Foreground = text;
        curBlock.FontFamily = boldCurrent ? boldFamily : family;
        curBlock.FontWeight = boldCurrent ? FontWeights.SemiBold : FontWeights.Normal;

        if (layoutChanged) Rebuild();
        else RestyleLines();
    }

    /// <summary>Troca só a cor de destaque (nova capa), sem reconstruir a letra nem mexer na rolagem.</summary>
    public void SetAccent(Brush accent)
    {
        accentBrush = accent;
    }

    /// <summary>doc = null mostra "emptyMessage" (ex.: "Letra não encontrada").</summary>
    private int builtRoman = -1;

    /// <summary>The romanization changed (a setting, new romanizations, a saved file): the lines made again.</summary>
    public void RefreshRoman()
    {
        if (builtRoman == LyricsRoman.Version || doc == null) return;
        Rebuild();
    }

    public void SetDocument(LyricsDoc? newDoc, string? emptyMessage = null)
    {
        if (ReferenceEquals(newDoc, doc) && message == emptyMessage) return;

        // A mesma letra chegando de novo (ex.: aviso repetido do MusicBee) não deve reconstruir a lista.
        if (newDoc != null && doc != null && message == emptyMessage && SameContent(newDoc, doc)) return;

        doc = newDoc;
        message = emptyMessage;
        Rebuild();
    }

    private static bool SameContent(LyricsDoc a, LyricsDoc b)
    {
        if (a.IsSynced != b.IsSynced || a.Lines.Count != b.Lines.Count) return false;
        for (int i = 0; i < a.Lines.Count; i++)
        {
            if (a.Lines[i].TimeMs != b.Lines[i].TimeMs || a.Lines[i].Text != b.Lines[i].Text) return false;
        }
        return true;
    }

    private void RestyleLines()
    {
        bool unsynced = IsUnsynced;
        for (int i = 0; i < blocks.Count; i++)
        {
            blocks[i].FontFamily = fontFamily;
            blocks[i].Foreground = unsynced || i == currentIndex ? textBrush : dimBrush;
        }
    }

    private void Rebuild()
    {
        builtRoman = LyricsRoman.Version;
        blocks.Clear();
        activeRuns = new List<Run>();
        activeWords = null;
        linePanel.Children.Clear();
        scrollHost.Children.Clear();
        currentIndex = -2;
        needsPlace = true;
        measuredWidth = -1;
        lineOffsets = Array.Empty<double>();
        lineHeights = Array.Empty<double>();
        shiftTarget = 0;
        manualUntil = DateTime.MinValue;

        panelShift.BeginAnimation(TranslateTransform.YProperty, null);
        panelShift.Y = 0;

        scrollHost.Visibility = Visibility.Collapsed;
        focusHost.Visibility = Visibility.Collapsed;
        messageBlock.Visibility = Visibility.Collapsed;

        if (doc == null || doc.Lines.Count == 0)
        {
            messageBlock.Text = message ?? "";
            messageBlock.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            return;
        }

        // Letra com tempo no estilo "uma linha" usa o painel de foco; todo o resto usa a lista rolável.
        if (doc.IsSynced && style == LyricsStyle.Focus)
        {
            focusHost.Visibility = Visibility.Visible;
            ShowFocusLines(-1);
            return;
        }

        bool unsynced = !doc.IsSynced;
        foreach (LyricsLine line in doc.Lines)
        {
            TextBlock tb = new()
            {
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = alignment,
                FontFamily = fontFamily,
                FontSize = unsynced ? fontSize * 0.85 : fontSize,
                FontStyle = italic ? FontStyles.Italic : FontStyles.Normal,
                Foreground = unsynced ? textBrush : dimBrush,
                Margin = new Thickness(0, unsynced ? 3 : 5, 0, unsynced ? 3 : 5),
                Opacity = 0,                       // aparece quando a lista é colocada (evita um piscar na posição errada)
            };
            FillInlines(tb.Inlines, line, noteForBlank: !unsynced);
            if (!unsynced)
            {
                int lineIndex = blocks.Count;
                tb.Cursor = System.Windows.Input.Cursors.Hand;
                tb.MouseLeftButtonUp += (_, _) => LineClicked?.Invoke(lineIndex);
            }
            linePanel.Children.Add(tb);
            blocks.Add(tb);
        }

        listCanvas.Children.Clear();
        listCanvas.Children.Add(linePanel);
        linePanel.Width = Math.Max(1, ActualWidth);
        scrollHost.Children.Add(listCanvas);
        scrollHost.Visibility = Visibility.Visible;
    }

    /// <summary>The romanization's runs are marked, so the word-by-word highlight only counts the line's own words.</summary>
    private const string RomanMark = "roman";

    private static List<Run> WordRuns(InlineCollection inlines) => inlines.OfType<Run>().Where(r => !Equals(r.Tag, RomanMark)).ToList();

    private void FillInlines(InlineCollection inlines, LyricsLine line, bool noteForBlank)
    {
        inlines.Clear();
        // romanized lyrics (Settings › Lyrics): only the romanization (no word-by-word then), or it under the line, smaller
        if (LyricsRoman.On && !string.IsNullOrWhiteSpace(line.Text))
        {
            string main = LyricsRoman.Shown(line.Text);
            string? under = LyricsRoman.Under(line.Text);
            if (!ReferenceEquals(main, line.Text) && main != line.Text)
            {
                inlines.Add(new Run(main));
                return;
            }
            if (under != null)
            {
                if (line.Words is { Count: > 0 }) foreach (LyricsWord w in line.Words) inlines.Add(new Run(w.Text));
                else inlines.Add(new Run(line.Text));
                inlines.Add(new LineBreak { Tag = RomanMark });
                inlines.Add(new Run(under) { Tag = RomanMark, FontSize = Math.Max(10, fontSize * LyricsRoman.Scale), FontStyle = FontStyles.Italic });
                return;
            }
        }
        if (line.Words is { Count: > 0 })
        {
            foreach (LyricsWord w in line.Words) inlines.Add(new Run(w.Text));
        }
        else if (string.IsNullOrWhiteSpace(line.Text))
        {
            inlines.Add(new Run(noteForBlank ? "♪" : " "));   // linha vazia com tempo = trecho instrumental
        }
        else
        {
            inlines.Add(new Run(line.Text));
        }
    }

    // ------------------------------------------------------------ andamento

    /// <summary>Chamado ~10x por segundo. progress = posição/duração (usado só em letra sem tempo).</summary>
    public void UpdatePosition(double positionMs, double progress)
    {
        if (doc == null || doc.Lines.Count == 0) return;

        if (!doc.IsSynced)
        {
            UpdateUnsynced(progress);
            return;
        }

        int index = doc.IndexAt(positionMs);
        // (going back one line only when the time really went back — a seek, a restart: the position as reported and as
        // guessed between reports can differ by a moment, and the highlight flashed between two lines at their border)
        if (index == currentIndex - 1 && currentIndex >= 1 && positionMs > lastPositionMs - 700 && doc.Lines[currentIndex].TimeMs - positionMs < 400)
            index = currentIndex;
        lastPositionMs = positionMs;
        if (index != currentIndex)
        {
            int old = currentIndex;
            currentIndex = index;

            if (style == LyricsStyle.Scroll)
            {
                HighlightScroll(old, index);
                PlaceCurrent(animate: old != -2);   // a primeira colocação depois de montar a lista não anima
            }
            else
            {
                ShowFocusLines(index);
            }
        }
        else if (needsPlace && style == LyricsStyle.Scroll)
        {
            PlaceCurrent(animate: false);
        }

        UpdateWords(positionMs);
    }

    // ------------------------------------------------------------ posicionamento (lista)

    /// <summary>Mede cada linha uma vez (por largura) e guarda onde ela começa e quanto ocupa.</summary>
    private void EnsureMeasured()
    {
        double width = ActualWidth;
        if (width <= 0 || blocks.Count == 0) return;
        if (Math.Abs(width - measuredWidth) < 0.5 && lineOffsets.Length == blocks.Count) return;

        lineHeights = new double[blocks.Count];
        lineOffsets = new double[blocks.Count];
        double y = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            blocks[i].Measure(new Size(width, double.PositiveInfinity));
            double h = blocks[i].DesiredSize.Height;   // já inclui as margens
            lineOffsets[i] = y;
            lineHeights[i] = h;
            y += h;
        }
        measuredWidth = width;
    }

    private bool CanPlace()
    {
        if (blocks.Count == 0 || ActualHeight <= 0 || ActualWidth <= 0)
        {
            needsPlace = true;
            return false;
        }

        EnsureMeasured();
        return lineOffsets.Length == blocks.Count;
    }

    private void PlaceNow(bool animate)
    {
        if (doc == null) return;
        if (!doc.IsSynced) PlaceUnsynced(animate);
        else if (style == LyricsStyle.Scroll) PlaceCurrent(animate);
    }

    /// <summary>Move a lista para "target" e ajusta a opacidade de cada linha para essa posição final.</summary>
    private void MoveTo(double target, bool animate, int milliseconds = 380)
    {
        shiftTarget = target;
        ApplyLineFade(target, animate);

        if (!animate)
        {
            panelShift.BeginAnimation(TranslateTransform.YProperty, null);
            panelShift.Y = target;
            return;
        }

        panelShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>1 no meio, caindo suavemente a 0 nas duas bordas (t = posição vertical, de 0 a 1).</summary>
    private static double EdgeFade(double y, double height)
    {
        // Zona de esmaecimento em PIXELS (20% da altura, entre 14 e 40 px). Em fração, uma área pequena
        // deixava quase todas as linhas transparentes.
        double zone = Math.Clamp(height * 0.20, 14, 40);
        return Math.Min(Smooth(y / zone), Smooth((height - y) / zone));
    }

    private void ApplyLineFade(double shift, bool animate)
    {
        double height = ActualHeight;
        if (height <= 0 || blocks.Count == 0) return;

        double[] targets = new double[blocks.Count];
        double brightest = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            double centerY = lineOffsets[i] + lineHeights[i] / 2 + shift;
            targets[i] = EdgeFade(centerY, height);
            brightest = Math.Max(brightest, targets[i]);
        }

        // Rede de segurança: se por qualquer motivo NENHUMA linha ficaria visível (área minúscula, posição
        // errada...), mostra todas sem esmaecer em vez de deixar a letra "sumir".
        if (brightest < 0.05 || height < 40)
            for (int i = 0; i < targets.Length; i++) targets[i] = 1;

        for (int i = 0; i < blocks.Count; i++)
        {
            double centerY = lineOffsets[i] + lineHeights[i] / 2 + shift;
            TextBlock block = blocks[i];
            double target = targets[i];

            bool farAway = centerY < -height || centerY > 2 * height;
            if (!animate || farAway)
            {
                if (Math.Abs(block.Opacity - target) > 0.001)
                {
                    block.BeginAnimation(OpacityProperty, null);
                    block.Opacity = target;
                }
            }
            else if (Math.Abs(block.Opacity - target) > 0.01)
            {
                block.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(320)));
            }
        }
    }

    // ------------------------------------------------------------ letra com tempo (estilo Scroll)

    private void HighlightScroll(int old, int index)
    {
        if (old >= 0 && old < blocks.Count)
        {
            blocks[old].Foreground = dimBrush;
            if (boldCurrent)
            {
                blocks[old].FontFamily = fontFamily;
                blocks[old].FontWeight = FontWeights.Normal;
                RemeasureLine(old);
            }
            foreach (Run r in activeRuns) r.ClearValue(TextElement.ForegroundProperty);
        }

        activeRuns = new List<Run>();
        activeWords = null;

        if (index >= 0 && index < blocks.Count)
        {
            blocks[index].Foreground = textBrush;
            if (boldCurrent)
            {
                blocks[index].FontFamily = boldFamily;
                blocks[index].FontWeight = FontWeights.SemiBold;
                RemeasureLine(index);
            }

            LyricsLine line = doc!.Lines[index];
            if (line.Words is { Count: > 0 })
            {
                List<Run> runs = WordRuns(blocks[index].Inlines);
                if (runs.Count == line.Words.Count)
                {
                    activeRuns = runs;
                    activeWords = line.Words;
                }
            }
        }
    }

    /// <summary>Depois de mudar a fonte de UMA linha, remede só ela e desloca as seguintes.</summary>
    private void RemeasureLine(int i)
    {
        if (i < 0 || i >= blocks.Count || lineOffsets.Length != blocks.Count || measuredWidth <= 0) return;

        blocks[i].Measure(new Size(measuredWidth, double.PositiveInfinity));
        double height = blocks[i].DesiredSize.Height;
        if (Math.Abs(height - lineHeights[i]) < 0.01) return;

        lineHeights[i] = height;
        double y = lineOffsets[i] + height;
        for (int j = i + 1; j < blocks.Count; j++)
        {
            lineOffsets[j] = y;
            y += lineHeights[j];
        }
    }

    /// <summary>Coloca a linha atual a 45% da altura. animate=false cola na posição (sem "escorregar").</summary>
    private void PlaceCurrent(bool animate)
    {
        if (!CanPlace()) return;

        int reference = Math.Clamp(currentIndex, 0, blocks.Count - 1);
        double center = lineOffsets[reference] + lineHeights[reference] / 2;
        needsPlace = false;
        MoveTo(ActualHeight * CenterFraction - center, animate);
    }

    // ------------------------------------------------------------ estilo Focus

    private void ShowFocusLines(int index)
    {
        if (doc == null) return;

        prevBlock.Text = index - 1 >= 0 ? LyricsRoman.Shown(doc.Lines[index - 1].Text) : "";
        nextBlock.Text = index + 1 < doc.Lines.Count ? LyricsRoman.Shown(doc.Lines[index + 1].Text) : "";

        activeRuns = new List<Run>();
        activeWords = null;

        curBlock.Inlines.Clear();
        if (index >= 0 && index < doc.Lines.Count)
        {
            LyricsLine line = doc.Lines[index];
            FillInlines(curBlock.Inlines, line, noteForBlank: true);
            if (string.IsNullOrWhiteSpace(line.Text)) { curBlock.Inlines.Clear(); curBlock.Inlines.Add(new Run("♪")); }

            if (line.Words is { Count: > 0 })
            {
                List<Run> runs = WordRuns(curBlock.Inlines);
                if (runs.Count == line.Words.Count)
                {
                    activeRuns = runs;
                    activeWords = line.Words;
                }
            }
        }

        curBlock.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    // ------------------------------------------------------------ palavra a palavra

    private void UpdateWords(double positionMs)
    {
        if (activeWords == null) return;
        for (int i = 0; i < activeRuns.Count && i < activeWords.Count; i++)
        {
            Brush wanted = positionMs >= activeWords[i].TimeMs ? accentBrush : textBrush;
            if (!ReferenceEquals(activeRuns[i].Foreground, wanted)) activeRuns[i].Foreground = wanted;
        }
    }

    // ------------------------------------------------------------ letra sem tempo

    /// <summary>Posição Y da lista no começo e no fim da música (o fim mostra a última linha na parte de baixo).</summary>
    private (double start, double end) UnsyncedRange()
    {
        double total = lineOffsets.Length > 0 ? lineOffsets[^1] + lineHeights[^1] : 0;
        double start = ActualHeight * 0.10;
        double end = Math.Min(start, ActualHeight * 0.90 - total);
        return (start, end);
    }

    /// <summary>Lyrics without times of their own don't follow the song: they stay where they're scrolled to
    /// (Settings › Lyrics).</summary>
    public bool NoAutoScroll { get; set; }

    private void PlaceUnsynced(bool animate)
    {
        if (!CanPlace()) return;

        (double start, double end) = UnsyncedRange();
        double target = NoAutoScroll ? Math.Clamp(shiftTarget, end, start)
            : DateTime.UtcNow < manualUntil
            ? Math.Clamp(shiftTarget, end, start)                          // o usuário rolou: mantém onde ele deixou
            : start + (end - start) * Math.Clamp(lastProgress, 0, 1);      // senão, segue a música

        needsPlace = false;
        MoveTo(target, animate, 300);
    }

    private void UpdateUnsynced(double progress)
    {
        lastProgress = progress;
        if (needsPlace)
        {
            PlaceUnsynced(animate: false);
            return;
        }

        if (NoAutoScroll || DateTime.UtcNow < manualUntil) return; // o usuário está rolando à mão

        (double start, double end) = UnsyncedRange();
        double target = start + (end - start) * Math.Clamp(progress, 0, 1);
        if (Math.Abs(target - shiftTarget) < 0.5) return;
        MoveTo(target, animate: true, 300);
    }

    /// <summary>Rola uma letra sem tempo à mão (pixels &gt; 0 = para baixo). O acompanhamento automático
    /// pausa por 12 s e depois volta a seguir a música.</summary>
    public void ScrollBy(double pixels)
    {
        if (!IsUnsynced || !CanPlace()) return;

        (double start, double end) = UnsyncedRange();
        manualUntil = DateTime.UtcNow.AddSeconds(12);
        MoveTo(Math.Clamp(shiftTarget - pixels, end, start), animate: true, 180);
    }
}
