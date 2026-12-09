using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>
/// A fila do mini player (a mesma "Fila" do player principal): ↑↓ escolhem, A toca a faixa, Y remove, X abre as opções
/// (tocar agora, tocar a seguir, mover para o fim, remover). A seleção acompanha a faixa movida ou, se foi removida, a anterior.
/// </summary>
public sealed class MiniQueuePage : MiniPage
{
    private readonly VirtualGrid grid = new() { SidePadding = 0, EdgePadding = 4 };
    private readonly TextBlock status = new() { FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0), IsHitTestVisible = false };
    private readonly TextBlock count = new() { FontSize = 13, Margin = new Thickness(6, 0, 6, 8) };

    private List<LibTrack> tracks = new();
    private int offset;
    private int currentIndex = -1;
    private bool received;
    private bool configured;
    private int? selectHint;

    public override string TitleKey => "menu.queue";

    private bool HasSelection => tracks.Count > 0 && grid.CursorIndex < tracks.Count;
    private int AbsoluteIndex => offset + grid.CursorIndex;

    public MiniQueuePage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        SetRow(count, 0);
        Children.Add(count);
        SetRow(grid, 1);
        Children.Add(grid);
        SetRow(status, 1);
        Children.Add(status);
        EdgeFade.Attach(grid);

        grid.Activated += index =>
        {
            grid.SetCursor(index, scroll: false);
            Jump();
        };
        grid.PreviewMouseWheel += (_, e) =>
        {
            JumpBy(e.Delta > 0 ? -2 : 2);
            e.Handled = true;
        };
    }

    public override void OnEnter(object? argument)
    {
        received = false;
        status.Text = "…";
        status.Visibility = Visibility.Visible;
        Restyle();
        Host.RequestMiniQueue(0, 1000);
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        status.FontFamily = style.Font;
        status.Foreground = style.DimBrush;
        count.FontFamily = style.Font;
        count.Foreground = style.DimBrush;
    }

    public override void Tick() => grid.Refresh();

    /// <summary>A fila mudou no MusicBee (mover, remover, adicionar): pede de novo se esta página está aberta.</summary>
    public void OnQueueChanged()
    {
        if (IsVisible) Host.RequestMiniQueue(0, 1000);
    }

    /// <summary>A fila chegou do MusicBee.</summary>
    public void OnQueue(List<LibTrack> list, int firstIndex, int current)
    {
        int cursor;
        if (!received || !HasSelection)
        {
            // Primeira lista desde que a página abriu: começa na faixa que toca
            tracks = list;
            offset = firstIndex;
            currentIndex = current;
            cursor = current >= offset ? Math.Clamp(current - offset, 0, Math.Max(0, tracks.Count - 1)) : 0;
        }
        else
        {
            // Atualização por uma mudança: a seleção fica na faixa movida; se foi removida, na anterior (ou na seguinte)
            cursor = QueueSelection.Choose(tracks, grid.CursorIndex, offset, list, firstIndex, selectHint, current - firstIndex);
            tracks = list;
            offset = firstIndex;
            currentIndex = current;
        }

        received = true;
        selectHint = null;
        Populate(cursor, center: !configured);
    }

    private void Populate(int cursor, bool center = false)
    {
        cursor = Math.Clamp(cursor, 0, Math.Max(0, tracks.Count - 1));
        const double height = 54;

        if (!configured)
        {
            configured = true;
            grid.CreateCell = () => new TrackRow();
            grid.MinCellWidth = 100000;
            grid.Gap = 3;
            grid.HeightForWidth = _ => height;
        }
        List<LibTrack> list = tracks;
        grid.BindCell = (cell, i, isCursor) =>
            ((TrackRow)cell).Bind(list[i], isCursor, offset + i == currentIndex, null, Host, rowHeight: height, showCover: true, place: RomanPlace.Queue);
        grid.SetItems(list.Count, cursor, center);

        count.Text = Host.Loc.Format("library.count_tracks", list.Count);
        status.Text = list.Count == 0 ? Host.Loc["mini.queue_empty"] : "";
        status.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================ ações

    private void Jump()
    {
        if (!HasSelection) return;
        Host.Send(new { cmd = "queue_jump", index = AbsoluteIndex, keep = Host.Config.QueueJumpKeepsPrevious, in_place = true });
    }

    private void Remove()
    {
        if (!HasSelection) return;
        int absolute = AbsoluteIndex;
        Host.Send(new { cmd = "queue_remove", index = absolute });

        // A lista já mostra a remoção e a seleção vai para a faixa ANTERIOR (se era a primeira, para a seguinte)
        int cursor = grid.CursorIndex;
        List<LibTrack> updated = new(tracks);
        updated.RemoveAt(cursor);
        tracks = updated;
        if (absolute < currentIndex) currentIndex--;
        else if (absolute == currentIndex) currentIndex = -1;
        Populate(cursor > 0 ? cursor - 1 : 0);
    }

    private void MoveNext()
    {
        if (!HasSelection || currentIndex < 0 || AbsoluteIndex == currentIndex) return;
        int source = AbsoluteIndex;
        int target = source > currentIndex ? currentIndex + 1 : currentIndex;
        selectHint = target;
        Host.Send(new { cmd = "queue_move_item", @from = source, to = target });
        Shell.ShowMessage(Host.Loc["queue.moved_next"]);
    }

    private void MoveEnd()
    {
        if (!HasSelection) return;
        if (AbsoluteIndex <= currentIndex)
        {
            Shell.ShowMessage(Host.Loc["queue.only_upcoming"]);
            return;
        }
        selectHint = offset + tracks.Count - 1;
        Host.Send(new { cmd = "queue_move_item", @from = AbsoluteIndex, to = int.MaxValue / 2 });
        Shell.ShowMessage(Host.Loc["queue.moved_end"]);
    }

    private void OpenOptions()
    {
        if (!HasSelection) return;
        LibTrack track = tracks[grid.CursorIndex];
        List<PopupItem> items = new()
        {
            new PopupItem { Label = Host.Loc["mini.play_now"], Activate = Jump },
            new PopupItem { Label = Host.Loc["queue.opt_next"], Activate = MoveNext },
            new PopupItem { Label = Host.Loc["queue.opt_end"], Activate = MoveEnd },
            new PopupItem { Label = Host.Loc["queue.opt_remove"], Activate = Remove },
        };
        if (Host.MusicVideoItem(PluginContext.FromTrack(track)) is PopupItem watch) items.Add(watch);   // (in the mini player itself)
        items.AddRange(Host.PluginItems(PluginContext.FromTrack(track)));
        Shell.ShowPopup(track.DisplayTitle, items);
    }

    /// <summary>Pula vários itens de uma vez (LT/RT e a roda do mouse), parando no começo e no fim da lista.</summary>
    private void JumpBy(int delta)
    {
        if (grid.Count == 0) return;
        grid.SetCursor(Math.Clamp(grid.CursorIndex + delta, 0, grid.Count - 1));
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up: grid.Move(0, -1); return true;
            case InputAction.Down: grid.Move(0, 1); return true;
            case InputAction.SeekBack: JumpBy(-8); return true;
            case InputAction.SeekForward: JumpBy(8); return true;
            case InputAction.Accept: Jump(); return true;
            case InputAction.RemoveItem: Remove(); return true;
            case InputAction.TrackOptions:
            case InputAction.Options:
                OpenOptions();
                return true;
            case InputAction.ToggleLyrics:   // (o mesmo botão — Y — é "remover" aqui: não alterna a letra)
            case InputAction.ToggleShuffle:
                return true;
            case InputAction.Left:           // ← abriu a fila no "Tocando agora"; → ou ← de novo fecham
            case InputAction.Right:
            case InputAction.Back:
                Shell.GoBackOrHome();
                return true;
        }
        return false;
    }
}
