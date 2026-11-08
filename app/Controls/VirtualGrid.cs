using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HtpcPlayer.Controls;

/// <summary>
/// Grade (ou lista, com 1 coluna) VIRTUALIZADA: só os itens visíveis existem como elementos e são reaproveitados ao
/// rolar. Funciona com bibliotecas de dezenas de milhares de itens.
/// Rolagem: as células ficam num contêiner que se move com UMA transformação (em vez de reposicionar cada célula a cada
/// quadro), então rolar custa quase nada. O cursor (item selecionado) é lógico, movido por teclado/controle.
/// </summary>
public sealed class VirtualGrid : Grid
{
    public static readonly DependencyProperty AnimatedOffsetProperty = DependencyProperty.Register(
        nameof(AnimatedOffset), typeof(double), typeof(VirtualGrid),
        new PropertyMetadata(0.0, (d, e) => ((VirtualGrid)d).OnOffsetChanged((double)e.NewValue)));

    /// <summary>Deslocamento de rolagem em pixels (animável).</summary>
    public double AnimatedOffset
    {
        get => (double)GetValue(AnimatedOffsetProperty);
        set => SetValue(AnimatedOffsetProperty, value);
    }

    /// <summary>Cria um elemento vazio (será reaproveitado). Defina antes de SetItems.</summary>
    public Func<FrameworkElement> CreateCell { get; set; } = () => new Border();

    /// <summary>Preenche o elemento com os dados do item "index"; o 3º argumento diz se é o item selecionado.</summary>
    public Action<FrameworkElement, int, bool> BindCell { get; set; } = (_, _, _) => { };

    /// <summary>Altura da célula a partir da largura (ex.: capa quadrada + legenda).</summary>
    public Func<double, double> HeightForWidth { get; set; } = width => width;

    public double MinCellWidth { get; set; } = 200;
    public double Gap { get; set; } = 18;

    /// <summary>Margem em cima e embaixo da lista.</summary>
    public double EdgePadding { get; set; } = 14;

    /// <summary>Margem dos lados: o item selecionado cresce um pouco e, sem isso, a borda dele era cortada nas grades de capas grandes.</summary>
    public double SidePadding { get; set; } = 16;

    /// <summary>Item clicado com o mouse.</summary>
    public event Action<int>? Activated;

    /// <summary>O cursor mudou de item (teclado, controle ou mouse).</summary>
    public event Action<int>? CursorChanged;

    public int Count { get; private set; }
    public int CursorIndex { get; private set; }
    public int Columns { get; private set; } = 1;
    public double CellWidth => cellWidth;

    private readonly Canvas content = new();
    private readonly TranslateTransform scroll = new();
    private double cellWidth = 200;
    private double cellHeight = 200;
    private double offset;
    private double offsetTarget;
    private int lastFirst = -1, lastLast = -2;
    private readonly Dictionary<int, FrameworkElement> live = new();
    private readonly Stack<FrameworkElement> pool = new();

    public VirtualGrid()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;   // para receber a roda do mouse
        Focusable = false;

        content.RenderTransform = scroll;
        Children.Add(content);

        SizeChanged += (_, _) =>
        {
            ComputeGeometry();

            // Voltando de uma página com painel lateral (álbum/artista), a largura só cresce DEPOIS que a lista foi montada: as colunas
            // mudam e a posição calculada com a largura antiga ficava muito mais para baixo. Recentraliza no item selecionado.
            if (recenterOnResize)
            {
                recenterOnResize = false;
                CenterCursor();
            }
            else if (offsetTarget > MaxOffset)
            {
                ScrollTo(MaxOffset, animate: false);   // a lista ficou mais curta: não deixa a posição passar do fim
            }

            RealizeAll(force: true);
            UpdateFade();
        };
    }

    /// <summary>Disparado quando a posição da rolagem, o tamanho ou a quantidade de itens mudam (o esmaecimento das bordas se atualiza).</summary>
    public event Action? ViewChanged;

    public double ScrollOffset => offset;
    public double ScrollMax => MaxOffset;

    private bool recenterOnResize;

    private void UpdateFade() => ViewChanged?.Invoke();

    private double RowPitch => cellHeight + Gap;
    private int RowCount => Count == 0 ? 0 : (Count + Columns - 1) / Columns;
    private double ContentHeight => RowCount == 0 ? 0 : RowCount * RowPitch - Gap + 2 * EdgePadding;
    private double MaxOffset => Math.Max(0, ContentHeight - ActualHeight);

    // ------------------------------------------------------------ dados

    /// <summary>Define quantos itens existem. Chame ResetCells antes se o TIPO de célula mudou.</summary>
    /// <param name="center">Centraliza o cursor na tela (ao voltar para uma lista) em vez de só deixá-lo visível.</param>
    public void SetItems(int count, int cursor = 0, bool center = false)
    {
        Count = Math.Max(0, count);
        CursorIndex = Math.Clamp(cursor, 0, Math.Max(0, Count - 1));

        ComputeGeometry();
        offsetTarget = 0;
        BeginAnimation(AnimatedOffsetProperty, null);
        offset = 0;
        SetValue(AnimatedOffsetProperty, 0.0);
        scroll.Y = 0;

        recenterOnResize = center;
        if (center) CenterCursor();
        else ScrollToCursor(animate: false);

        RealizeAll(force: true, rebind: true);
        UpdateFade();
    }

    public void ResetCells()
    {
        foreach (FrameworkElement cell in live.Values) content.Children.Remove(cell);
        live.Clear();
        pool.Clear();
        lastFirst = -1;
        lastLast = -2;
    }

    /// <summary>Refaz o conteúdo de todas as células visíveis.</summary>
    public void Refresh()
    {
        foreach (KeyValuePair<int, FrameworkElement> kv in live) BindCell(kv.Value, kv.Key, kv.Key == CursorIndex);
    }

    public void RefreshItem(int index)
    {
        if (live.TryGetValue(index, out FrameworkElement? cell)) BindCell(cell, index, index == CursorIndex);
    }

    // ------------------------------------------------------------ geometria

    private void ComputeGeometry()
    {
        double width = ActualWidth - 2 * SidePadding;
        if (width <= 0) return;

        Columns = Math.Max(1, (int)Math.Floor((width + Gap) / (MinCellWidth + Gap)));
        cellWidth = (width - (Columns - 1) * Gap) / Columns;
        cellHeight = Math.Max(1, HeightForWidth(cellWidth));
    }

    private FrameworkElement MakeCell()
    {
        FrameworkElement cell = CreateCell();
        cell.Cursor = Cursors.Hand;
        cell.MouseLeftButtonUp += OnCellClick;
        cell.MouseMove += OnCellMove;
        return cell;
    }

    /// <summary>Desliga a seleção por passar o mouse (ex.: enquanto se reordena uma fila, quando só as setas movem).</summary>
    public bool HoverEnabled { get; set; } = true;

    private void OnCellMove(object sender, MouseEventArgs e)
    {
        if (!HoverEnabled || sender is not FrameworkElement { Tag: int index } || index == CursorIndex) return;
        if (MouseNav.Hover(e)) SetCursor(index, scroll: false);
    }

    private void OnCellClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is int index)
        {
            SetCursor(index, scroll: false);
            Activated?.Invoke(index);
        }
    }

    private void OnOffsetChanged(double value)
    {
        offset = value;
        scroll.Y = -value;     // rolar = mover o contêiner inteiro, uma só transformação
        RealizeAll(force: false);
        UpdateFade();
    }

    /// <summary>Cria/recicla as células que cruzam a área visível e as posiciona (só quando o intervalo visível mudou).</summary>
    private void RealizeAll(bool force, bool rebind = false)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        int first = 0, last = -1;
        if (Count > 0)
        {
            int firstRow = Math.Max(0, (int)Math.Floor((offset - EdgePadding) / RowPitch));
            int lastRow = Math.Min(RowCount - 1, (int)Math.Floor((offset + ActualHeight - EdgePadding) / RowPitch));
            first = firstRow * Columns;
            last = Math.Min(Count - 1, lastRow * Columns + Columns - 1);
        }

        if (!force && first == lastFirst && last == lastLast) return;
        lastFirst = first;
        lastLast = last;

        foreach (int index in live.Keys.Where(i => i < first || i > last).ToList())
        {
            FrameworkElement gone = live[index];
            live.Remove(index);
            content.Children.Remove(gone);
            pool.Push(gone);
        }

        for (int i = first; i <= last; i++)
        {
            bool isNew = false;
            if (!live.TryGetValue(i, out FrameworkElement? cell))
            {
                cell = pool.Count > 0 ? pool.Pop() : MakeCell();
                live[i] = cell;
                content.Children.Add(cell);
                isNew = true;
            }

            int row = i / Columns, col = i % Columns;
            Canvas.SetLeft(cell, SidePadding + col * (cellWidth + Gap));
            Canvas.SetTop(cell, EdgePadding + row * RowPitch);

            if (isNew || Math.Abs(cell.Width - cellWidth) > 0.5 || Math.Abs(cell.Height - cellHeight) > 0.5)
            {
                cell.Width = cellWidth;
                cell.Height = cellHeight;
            }

            if (isNew || rebind)
            {
                cell.Tag = i;
                BindCell(cell, i, i == CursorIndex);
            }
        }
    }

    // ------------------------------------------------------------ cursor e rolagem

    public void SetCursor(int index, bool scroll = true)
    {
        if (Count == 0) return;
        index = Math.Clamp(index, 0, Count - 1);

        int old = CursorIndex;
        CursorIndex = index;
        RefreshItem(old);
        RefreshItem(index);
        if (scroll) ScrollToCursor(animate: true);
        CursorChanged?.Invoke(index);
    }

    /// <summary>Move o cursor. Devolve false se bateu na borda (a tela pode usar isso, ex.: trocar de aba).</summary>
    public bool Move(int dx, int dy)
    {
        if (Count == 0) return false;

        int row = CursorIndex / Columns, col = CursorIndex % Columns;
        int newCol = col + dx, newRow = row + dy;
        if (newCol < 0 || newCol >= Columns || newRow < 0) return false;

        int index = newRow * Columns + newCol;
        if (index >= Count)
        {
            if (dy > 0 && newRow * Columns < Count) index = Count - 1; // última linha incompleta
            else return false;
        }

        SetCursor(index);
        return true;
    }

    public void PageBy(int rows)
    {
        if (Count == 0) return;
        SetCursor(CursorIndex + rows * Columns);
    }

    private void CenterCursor()
    {
        if (Count == 0 || ActualHeight <= 0) return;
        double top = EdgePadding + (CursorIndex / Columns) * RowPitch;
        ScrollTo(Math.Clamp(top - (ActualHeight - cellHeight) / 2, 0, MaxOffset), animate: false);
    }

    private void ScrollToCursor(bool animate)
    {
        if (Count == 0 || ActualHeight <= 0) return;

        int row = CursorIndex / Columns;
        double top = EdgePadding + row * RowPitch;
        double bottom = top + cellHeight;
        double margin = Math.Min(28, cellHeight * 0.25);

        double target = offsetTarget;
        if (top - target < margin) target = top - margin;
        else if (bottom - target > ActualHeight - margin) target = bottom - ActualHeight + margin;

        ScrollTo(Math.Clamp(target, 0, MaxOffset), animate);
    }

    private void ScrollTo(double target, bool animate, int milliseconds = 240)
    {
        offsetTarget = target;
        if (animate) recenterOnResize = false;   // o usuário rolou: não recentraliza mais

        if (!animate)
        {
            BeginAnimation(AnimatedOffsetProperty, null);
            AnimatedOffset = target;
            return;
        }

        BeginAnimation(AnimatedOffsetProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ScrollTo(Math.Clamp(offsetTarget - e.Delta, 0, MaxOffset), animate: true, milliseconds: 140);
        e.Handled = true;
    }
}
