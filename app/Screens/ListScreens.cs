using System.Windows;
using System.Windows.Controls;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// A fila de reprodução ("Tocando agora" do MusicBee). A pula para a faixa, o botão de favorito marca a faixa, o botão de
/// opções abre as ações (tocar, tocar a seguir, mover, reordenar, remover) e "reordenar" deixa mover a faixa com ↑↓.
/// </summary>
public sealed class QueueScreen : ScreenPage
{
    private readonly Grid root = new();
    private readonly VirtualGrid grid = new();
    private readonly TextBlock title = new() { FontSize = 34 };
    private readonly TextBlock countText = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock status = new() { FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    private List<LibTrack> tracks = new();
    private int offset;
    private int currentIndex = -1;
    private bool received;
    private bool grabbing;
    private int grabOrigin;
    private List<LibTrack>? grabSnapshot;
    private int grabSnapshotCurrent;
    private int? selectHint;   // posição (na fila toda) para onde acabamos de mandar a faixa selecionada

    /// <summary>Enquanto a faixa está "agarrada" (reordenando), a tela não recarrega a fila do MusicBee.</summary>
    public bool IsGrabbing => grabbing;

    public QueueScreen(IScreenHost host) : base(host)
    {
        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(title);
        root.Children.Add(countText);

        grid.Activated += _ => Jump();
        Grid.SetRow(grid, 1);
        grid.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(grid);
        EdgeFade.Attach(grid);
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        Children.Add(root);

        grid.CreateCell = () => new TrackRow();
        grid.MinCellWidth = 100000;
        grid.Gap = 4;
        grid.HeightForWidth = _ => TrackRow.Height_;
        grid.BindCell = (cell, i, isCursor) =>
            ((TrackRow)cell).Bind(tracks[i], isCursor, offset + i == currentIndex, null, Host, grabbed: grabbing && isCursor, place: RomanPlace.Queue);
    }

    public override void OnShow()
    {
        received = false;
        grabbing = false;
        grid.HoverEnabled = true;
        Host.RequestQueue();
        Restyle();
        Populate(CursorOnPlaying());
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        root.Margin = PageMargin;
        title.FontSize = style.Def.TitleSize;
        title.FontFamily = style.TitleFont;
        countText.Margin = new Thickness(0, Math.Max(0, (style.Def.TitleSize * 1.36 - countText.FontSize * 1.36) / 2), 0, 0);   // centro vertical do título
        title.Text = Host.MenuText(L("menu.queue"));
        title.Foreground = style.TextBrush;
        countText.Foreground = style.DimBrush;
        status.Foreground = style.SecondaryBrush;
        grid.Refresh();
    }

    /// <summary>A faixa tocando mudou: só atualiza a marca de "tocando".</summary>
    public override void DataChanged() => grid.Refresh();
    public override void PlayingChanged() => grid.Refresh();

    /// <summary>Ao abrir a tela a seleção começa na faixa que está tocando.</summary>
    private int CursorOnPlaying() =>
        currentIndex >= offset ? Math.Clamp(currentIndex - offset, 0, Math.Max(0, tracks.Count - 1)) : grid.CursorIndex;

    public void SetQueue(List<LibTrack> list, int firstIndex, int current)
    {
        int cursor;
        if (!received || !HasSelection)
        {
            // Primeira lista desde que a tela abriu: começa na faixa que toca
            tracks = list;
            offset = firstIndex;
            currentIndex = current;
            cursor = CursorOnPlaying();
        }
        else
        {
            // Atualização por uma mudança: a seleção fica na faixa movida; se ela foi removida, na anterior (ou na seguinte)
            cursor = QueueSelection.Choose(tracks, grid.CursorIndex, offset, list, firstIndex, selectHint, current - firstIndex);
            tracks = list;
            offset = firstIndex;
            currentIndex = current;
        }

        received = true;
        selectHint = null;
        Populate(cursor);
    }

    private void Populate(int cursor)
    {
        cursor = Math.Clamp(cursor, 0, Math.Max(0, tracks.Count - 1));
        grid.SetItems(tracks.Count, cursor);
        countText.Text = Host.Loc.Format("library.count_tracks", tracks.Count);

        status.Visibility = tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        status.Text = received ? L("queue.empty") : L("queue.loading");
        Host.RefreshHints();
    }

    // ------------------------------------------------------------ ações

    private bool HasSelection => tracks.Count > 0 && grid.CursorIndex < tracks.Count;
    private int AbsoluteIndex => offset + grid.CursorIndex;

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

        // A lista já mostra a remoção e a seleção vai para a faixa ANTERIOR (se era a primeira, para a seguinte).
        // Assim apertar remover de novo tira a faixa certa, sem esperar a resposta do MusicBee.
        int cursor = grid.CursorIndex;
        List<LibTrack> updated = new(tracks);
        updated.RemoveAt(cursor);
        tracks = updated;
        if (absolute < currentIndex) currentIndex--;
        else if (absolute == currentIndex) currentIndex = -1;
        Populate(cursor > 0 ? cursor - 1 : 0);
    }

    private void Ban()
    {
        if (!HasSelection) return;
        LibTrack track = tracks[grid.CursorIndex];
        track.Banned = !track.Banned;
        if (track.Banned) track.Favorite = false;
        Host.SetBan(track.Url, track.Banned);
        grid.RefreshItem(grid.CursorIndex);
    }

    private void Favorite()
    {
        if (!HasSelection) return;
        LibTrack track = tracks[grid.CursorIndex];
        track.Favorite = !track.Favorite;
        Host.SetFavorite(track.Url, track.Favorite);
        grid.RefreshItem(grid.CursorIndex);
    }

    /// <summary>Coloca a faixa logo depois da que está tocando.</summary>
    private void MoveToNext()
    {
        if (!HasSelection || currentIndex < 0) return;
        int source = AbsoluteIndex;
        if (source == currentIndex) return;
        int target = source > currentIndex ? currentIndex + 1 : currentIndex;
        selectHint = target;   // a seleção acompanha a faixa movida
        Host.Send(new { cmd = "queue_move_item", @from = source, to = target });
        Host.ShowToast(L("queue.moved_next"));
    }

    private void MoveToEnd()
    {
        if (!HasSelection) return;
        selectHint = offset + tracks.Count - 1;
        Host.Send(new { cmd = "queue_move_item", @from = AbsoluteIndex, to = int.MaxValue / 2 });
        Host.ShowToast(L("queue.moved_end"));
    }

    private void BeginGrab()
    {
        if (!HasSelection) return;
        grabbing = true;
        grid.HoverEnabled = false;   // reordenando: só as setas movem
        grabOrigin = AbsoluteIndex;
        grabSnapshot = new List<LibTrack>(tracks);
        grabSnapshotCurrent = currentIndex;
        grid.Refresh();
        Host.RefreshHints();
    }

    /// <summary>Solta a faixa: confirmar manda UM comando ao MusicBee (origem → destino); cancelar volta a lista como estava.</summary>
    public void EndGrab(bool commit)
    {
        if (!grabbing) return;
        grabbing = false;
        grid.HoverEnabled = true;

        if (commit)
        {
            int destination = AbsoluteIndex;
            if (destination != grabOrigin)
            {
                selectHint = destination;
                Host.Send(new { cmd = "queue_move_item", @from = grabOrigin, to = destination });
            }
        }
        else if (grabSnapshot != null)
        {
            tracks = grabSnapshot;
            currentIndex = grabSnapshotCurrent;
            grid.SetItems(tracks.Count, Math.Clamp(grabOrigin - offset, 0, Math.Max(0, tracks.Count - 1)));
        }

        grabSnapshot = null;
        grid.Refresh();
        Host.RefreshHints();
    }

    /// <summary>Move a faixa agarrada uma posição (já na tela; o MusicBee é avisado a cada passo).</summary>
    /// <summary>Move a faixa agarrada uma posição, só na tela (o MusicBee é avisado quando você solta).</summary>
    private void MoveGrabbed(int direction)
    {
        int i = grid.CursorIndex, j = i + direction;
        if (j < 0 || j >= tracks.Count) return;

        (tracks[i], tracks[j]) = (tracks[j], tracks[i]);
        if (offset + i == currentIndex) currentIndex = offset + j;
        else if (offset + j == currentIndex) currentIndex = offset + i;

        grid.SetCursor(j);
        grid.Refresh();
    }

    private void OpenOptions()
    {
        if (!HasSelection) return;
        LibTrack track = tracks[grid.CursorIndex];

        List<PopupItem> items = new()
        {
            new PopupItem { Label = L("queue.opt_play"), Activate = Jump },
            new PopupItem { Label = L("queue.opt_next"), Activate = MoveToNext },
            new PopupItem { Label = L("queue.opt_end"), Activate = MoveToEnd },
            new PopupItem { Label = L("queue.opt_reorder"), Activate = BeginGrab },
            new PopupItem { Label = L(track.Favorite ? "queue.opt_unfavorite" : "queue.opt_favorite"), Activate = Favorite },
            new PopupItem { Label = L(track.Banned ? "queue.opt_unban" : "queue.opt_ban"), Activate = Ban },
            new PopupItem { Label = L("queue.opt_remove"), Activate = Remove },
        };
        List<string> names = new() { track.DisplayTitle, track.Artist, track.Album };
        if (names.Any(Romanizer.NeedsRomanization))
            items.Add(new PopupItem { Label = L("roman.edit"), Activate = () => Host.EditRomanization(names) });
        items.AddRange(Host.PluginItems(PluginContext.FromTrack(track)));
        Host.ShowPopup(track.DisplayTitle, items);
    }

    public override bool HandleAction(InputAction action)
    {
        if (grabbing)
        {
            switch (action)
            {
                case InputAction.Up: MoveGrabbed(-1); break;
                case InputAction.Down: MoveGrabbed(1); break;
                case InputAction.Accept:
                    EndGrab(commit: true);
                    break;
                case InputAction.Back:
                    EndGrab(commit: false);
                    break;
            }
            return true;   // enquanto reordena, nada mais age
        }

        switch (action)
        {
            case InputAction.Up: grid.Move(0, -1); return true;
            case InputAction.Down: grid.Move(0, 1); return true;
            case InputAction.LyricsScrollUp: grid.PageBy(-3); return true;
            case InputAction.LyricsScrollDown: grid.PageBy(3); return true;
            case InputAction.Accept: Jump(); return true;
            case InputAction.RemoveItem: Remove(); return true;
            case InputAction.ToggleFavorite: Favorite(); return true;
            case InputAction.ToggleBan: Ban(); return true;
            case InputAction.Options:
            case InputAction.TrackOptions: OpenOptions(); return true;
            case InputAction.PlayNext: MoveToNext(); return true;
        }
        return false;
    }

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            if (grabbing)
            {
                return new List<(InputAction, string)>
                {
                    (InputAction.Up, "hint.move_up"),
                    (InputAction.Down, "hint.move_down"),
                    (InputAction.Accept, "hint.drop"),
                    (InputAction.Back, "hint.cancel"),
                };
            }

            return new List<(InputAction, string)>
            {
                (InputAction.Accept, "hint.play"),
                (InputAction.ToggleFavorite, "hint.favorite"),
                (InputAction.TrackOptions, "hint.track_options"),
                (InputAction.RemoveItem, "hint.remove"),
                (InputAction.Back, "hint.back"),
            };
        }
    }
}
