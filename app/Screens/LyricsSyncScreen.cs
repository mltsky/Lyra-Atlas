using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// Sincronização de letras sem tempo: a música toca e você marca (A, Enter ou Espaço) o instante em que cada linha começa a ser cantada.
/// RB / PageDown insere uma LINHA EM BRANCO com o tempo atual (o intervalo instrumental ou o fim de um verso).
/// A sincronização NÃO termina sozinha: você escolhe quando (botão de opções), ou, se a música acabar, o aplicativo pergunta se quer salvar.
/// O resultado é um arquivo .lrc ao lado da música. B desfaz, X volta 5 s, Y pausa/continua.
/// </summary>
public sealed class LyricsSyncScreen : ScreenPage
{
    private readonly Grid root = new();
    private readonly TextBlock title = new() { FontSize = 30 };
    private readonly TextBlock instruction = new() { FontSize = 17, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) };
    private readonly TextBlock clock = new() { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly StackPanel list = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<(Border Host, TextBlock Time, TextBlock Text)> views = new();

    private List<string> lines = new();     // texto de cada entrada ("" = linha em branco inserida por você)
    private List<double> times = new();     // tempo de cada entrada; -1 = ainda não marcada
    private int index;                      // próxima entrada a marcar (== lines.Count quando todas estão marcadas)
    private bool started;
    private bool ended;                     // a música acabou e já perguntamos se quer salvar
    private bool resync;                    // ressincronizar uma letra que já tem tempos (mesmo processo, trocando o tempo de cada linha)
    private List<string> originalLines = new();   // as linhas de antes de começar ("Recomeçar" volta a elas)
    private bool editing;                   // modo de EDIÇÃO de uma letra que já tem tempos (em vez de sincronizar uma sem tempos)
    private int sel;                        // linha selecionada na edição
    private bool dirty;                     // há mudanças ainda não salvas
    private bool hadWords;                  // a letra original tinha tempo por palavra (será perdido ao salvar linha a linha)
    private string url = "", trackTitle = "", artist = "", album = "";

    public LyricsSyncScreen(IScreenHost host) : base(host)
    {
        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(instruction, 1);
        scroll.Content = list;
        Grid.SetRow(scroll, 2);
        root.Children.Add(title);
        root.Children.Add(clock);
        root.Children.Add(instruction);
        root.Children.Add(scroll);
        Children.Add(root);
        EdgeFade.Attach(scroll);
        timer.Tick += (_, _) => OnTick();
    }

    /// <summary>Prepara a sincronização das linhas de uma letra que ainda não tem tempos.</summary>
    public void Begin(string trackUrl, string titleText, string artistText, string albumText, IReadOnlyList<string> lyricLines)
    {
        url = trackUrl;
        trackTitle = titleText;
        artist = artistText;
        album = albumText;
        lines = lyricLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        index = 0;
        started = false;
        ended = false;
        editing = false;
        resync = false;
        dirty = false;
        originalLines = lines.ToList();
    }

    /// <summary>
    /// RESSINCRONIZAR uma letra que já tem tempos: o mesmo processo de sincronizar (A marca cada linha), mas sobre as linhas que já existem,
    /// inclusive as em branco: cada linha ganha um tempo novo no lugar do antigo.
    /// </summary>
    public void BeginResync(string trackUrl, string titleText, string artistText, string albumText, IReadOnlyList<string> texts)
    {
        url = trackUrl;
        trackTitle = titleText;
        artist = artistText;
        album = albumText;
        lines = texts.Select(t => t.Trim()).ToList();
        times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        index = 0;
        started = false;
        ended = false;
        editing = false;
        resync = true;
        dirty = false;
        originalLines = lines.ToList();
    }

    /// <summary>Edição de uma letra que JÁ tem tempos: ajustar tempos, mudar o texto, inserir e apagar linhas, e salvar de novo no .lrc.</summary>
    public void BeginEdit(string trackUrl, string titleText, string artistText, string albumText, IReadOnlyList<(double Time, string Text)> synced, bool hadWordTiming)
    {
        url = trackUrl;
        trackTitle = titleText;
        artist = artistText;
        album = albumText;
        lines = synced.Select(x => x.Text.Trim()).ToList();
        times = synced.Select(x => Math.Max(0, x.Time)).ToList();
        index = 0;
        started = false;
        ended = false;
        editing = true;
        resync = false;
        sel = 0;
        dirty = false;
        hadWords = hadWordTiming;
    }

    public override void OnShow()
    {
        BuildViews();
        Restyle();
        timer.Start();
    }

    public override void OnHide() => timer.Stop();

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        root.Margin = PageMargin;
        title.FontSize = style.Def.TitleSize;
        title.FontFamily = style.TitleFont;
        title.Foreground = style.TextBrush;
        title.Text = Host.MenuText(L(editing ? "sync.edit_title" : resync ? "sync.resync_title" : "sync.title")) + "   ·   " + trackTitle;
        instruction.Foreground = style.SecondaryBrush;
        clock.Foreground = style.DimBrush;
        Refresh();
    }

    private void BuildViews()
    {
        list.Children.Clear();
        views.Clear();
        foreach (string text in lines)
        {
            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock time = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
            TextBlock line = new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(line, 1);
            grid.Children.Add(time);
            grid.Children.Add(line);
            Border host = new() { Child = grid, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 2) };
            list.Children.Add(host);
            views.Add((host, time, line));
        }
    }

    private void Refresh()
    {
        ScreenTheme style = Host.Style;
        for (int i = 0; i < views.Count && i < lines.Count; i++)
        {
            (Border host, TextBlock time, TextBlock text) = views[i];
            bool stamped = times[i] >= 0;
            bool current = editing ? i == sel : started && i == index;
            bool blank = lines[i].Length == 0;

            text.FontFamily = style.Font;
            time.FontFamily = style.Font;
            text.Text = blank ? "♪  " + L("sync.blank_line") : lines[i];
            text.FontStyle = blank ? FontStyles.Italic : FontStyles.Normal;
            text.FontSize = current ? 28 : 20;
            text.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            text.Foreground = current ? style.TextBrush : editing ? (blank ? style.DimBrush : style.SecondaryBrush) : stamped ? (blank ? style.DimBrush : style.AccentBrush) : style.DimBrush;
            time.Text = stamped ? FormatTime(times[i]) : "";
            time.Foreground = style.DimBrush;
            style.Mark.Apply(host, null, current, lead: 12, radius: style.Def.RowRadius);
        }

        instruction.Text = editing ? L("sync.edit_intro")
            : !started ? L("sync.intro")
            : index >= lines.Count ? L("sync.all_marked")
            : Host.Loc.Format("sync.progress", index + 1, lines.Count);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            int target = Math.Min(editing ? sel : index, views.Count - 1);
            if (target >= 0 && views[target].Host.IsLoaded) SmoothScroll.Reveal(scroll, views[target].Host, list);
        }));
        Host.RefreshHints();
    }

    private void OnTick()
    {
        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            CrashLog.Write("sincronização da letra (relógio)", ex);
        }
    }

    private void Tick()
    {
        clock.Text = FormatClock(Host.PositionMs) + " / " + FormatClock(Host.DurationMs);
        if (!started || ended) return;

        // A música acabou (ou passou para a próxima): pergunta se quer salvar o que foi marcado
        bool trackChanged = Host.CurrentTrack?.Url != url;
        bool stoppedAtEnd = !Host.IsPlaying && Host.DurationMs > 0 && Host.PositionMs >= Host.DurationMs - 800;
        if (trackChanged || stoppedAtEnd)
        {
            ended = true;
            SongEnded(trackChanged);
        }
    }

    // ================================================================ ações

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints => editing
        ? new List<(InputAction, string)>
        {
            (InputAction.Accept, "hint.play_line"),
            (InputAction.Left, "hint.earlier"),
            (InputAction.Right, "hint.later"),
            (InputAction.TrackOptions, "hint.edit_text"),
            (InputAction.RemoveItem, "hint.pause_play"),
            (InputAction.Options, "hint.options"),
            (InputAction.Back, "hint.back"),
        }
        : !started
        ? new List<(InputAction, string)> { (InputAction.Accept, "hint.start_sync"), (InputAction.Back, "hint.back") }
        : new List<(InputAction, string)>
        {
            (InputAction.Accept, "hint.mark_line"),
            (InputAction.NextTrack, "hint.blank_line"),
            (InputAction.ToggleFavorite, "hint.delete_line"),
            (InputAction.Back, "hint.undo"),
            (InputAction.TrackOptions, "hint.rewind"),
            (InputAction.SeekForward, "hint.forward"),
            (InputAction.RemoveItem, "hint.pause_play"),
            (InputAction.Options, "hint.finish"),
        };

    public override bool HandleAction(InputAction action)
    {
        try
        {
            return HandleCore(action);
        }
        catch (Exception ex)
        {
            CrashLog.Write("sincronização da letra", ex);
            Host.ShowToast(Host.Loc.Format("sync.save_failed", ex.Message));
            return true;
        }
    }

    private bool HandleCore(InputAction action)
    {
        if (editing) return HandleEdit(action);

        if (!started)
        {
            if (action != InputAction.Accept) return false;
            Start();
            return true;
        }

        switch (action)
        {
            case InputAction.Accept:
            case InputAction.PlayPause:   // Espaço também marca (como nos editores de LRC)
                Stamp();
                return true;
            case InputAction.NextTrack:
                InsertBlank();
                return true;
            case InputAction.Back:
                if (index == 0 && times.All(t => t < 0) && lastDeleted == null) return false;   // nada marcado: sai
                Undo();
                return true;
            case InputAction.TrackOptions:
            case InputAction.SeekBack:
            case InputAction.Left:
                Host.SeekTo(Math.Max(0, Host.PositionMs - 5000));
                return true;
            case InputAction.SeekForward:   // avançar na música sem marcar nada
            case InputAction.Right:
                Host.SeekTo(Math.Min(Host.DurationMs > 0 ? Host.DurationMs : double.MaxValue, Host.PositionMs + 5000));
                return true;
            case InputAction.ToggleFavorite:
                DeleteCurrentLine();
                return true;
            case InputAction.RemoveItem:
                Host.TogglePlayPause();
                return true;
            case InputAction.Options:
                FinishMenu();
                return true;
        }
        return false;
    }

    private void Start()
    {
        Host.SeekTo(0);
        if (!Host.IsPlaying) Host.TogglePlayPause();
        started = true;
        ended = false;
        index = 0;
        Refresh();
    }

    /// <summary>O instante atual, já compensando o tempo de reação e mantendo os tempos crescentes.</summary>
    private double NowStamp()
    {
        double t = Math.Max(0, Host.PositionMs - Host.Config.LyricsSyncOffsetMs);
        if (index > 0 && times[index - 1] >= 0 && t <= times[index - 1]) t = times[index - 1] + 50;
        return t;
    }

    private void Stamp()
    {
        if (index >= lines.Count)
        {
            Host.ShowToast(L("sync.all_marked"));   // não termina sozinha: insira uma linha em branco ou termine pelo botão de opções
            return;
        }
        times[index] = NowStamp();
        index++;
        lastDeleted = null;
        Refresh();
    }

    /// <summary>Insere uma linha em branco com o tempo atual (fim de um verso, trecho instrumental).</summary>
    private void InsertBlank()
    {
        lines.Insert(index, "");
        times.Insert(index, NowStamp());
        index++;
        BuildViews();
        Refresh();
        SoundService.Instance?.Play(UiSound.Toggle);
    }

    private (int At, string Text, double Time)? lastDeleted;

    /// <summary>Apaga, no meio da sincronização, a linha que está esperando ser marcada (ex.: "[Refrão]" ou lixo na letra). "Voltar" a traz de volta.</summary>
    private void DeleteCurrentLine()
    {
        if (index >= lines.Count)
        {
            Host.ShowToast(L("sync.all_marked"));
            return;
        }
        lastDeleted = (index, lines[index], times[index]);
        lines.RemoveAt(index);
        times.RemoveAt(index);
        BuildViews();
        Refresh();
        Host.ShowToast(L("sync.line_deleted"));
        SoundService.Instance?.Play(UiSound.Toggle);
    }

    private void Undo()
    {
        if (lastDeleted is (int at, string text, double time) && at == index)
        {
            lines.Insert(at, text);
            times.Insert(at, time);
            lastDeleted = null;
            BuildViews();
            Refresh();
            return;
        }

        if (index > 0) index--;

        if (lines[index].Length == 0)
        {
            // Uma linha em branco inserida: desfazer remove a linha inteira
            lines.RemoveAt(index);
            times.RemoveAt(index);
            BuildViews();
        }
        else
        {
            times[index] = -1;
        }

        // Volta a música um pouco antes da linha anterior para marcar de novo
        double back = index > 0 && times[index - 1] >= 0 ? Math.Max(0, times[index - 1] - 1500) : 0;
        Host.SeekTo(back);
        Refresh();
    }


    // ================================================================ edição de uma letra já sincronizada

    private bool HandleEdit(InputAction action)
    {
        if (lines.Count == 0) return action != InputAction.Back;

        switch (action)
        {
            case InputAction.Up: MoveSelection(-1); return true;
            case InputAction.Down: MoveSelection(1); return true;
            case InputAction.Left: Nudge(-100); return true;           // 0,1 s mais cedo
            case InputAction.Right: Nudge(100); return true;           // 0,1 s mais tarde
            case InputAction.PrevTrack: Nudge(-1000); return true;     // 1 s mais cedo
            case InputAction.NextTrack: Nudge(1000); return true;      // 1 s mais tarde
            case InputAction.Accept: Audition(); return true;
            case InputAction.TrackOptions: EditText(); return true;
            case InputAction.RemoveItem: Host.TogglePlayPause(); return true;
            case InputAction.Options: EditMenu(); return true;
            case InputAction.Back:
                if (!dirty) return false;
                AskDiscard();
                return true;
        }
        return false;
    }

    private void MoveSelection(int delta)
    {
        sel = Math.Clamp(sel + delta, 0, lines.Count - 1);
        Refresh();
    }

    /// <summary>Toca a partir de um pouco antes da linha selecionada, para ouvir como ficou o tempo dela.</summary>
    private void Audition()
    {
        Host.SeekTo(Math.Max(0, times[sel] - 1500));
        if (!Host.IsPlaying) Host.TogglePlayPause();
    }

    private void Nudge(double deltaMs)
    {
        times[sel] = Math.Max(0, times[sel] + deltaMs);
        Changed();
    }

    /// <summary>Mantém as linhas em ordem de tempo (a seleção acompanha a linha que foi movida).</summary>
    private void Resort()
    {
        int[] order = Enumerable.Range(0, lines.Count).OrderBy(i => times[i]).ThenBy(i => i).ToArray();
        if (order.SequenceEqual(Enumerable.Range(0, lines.Count))) return;

        int newSel = Array.IndexOf(order, sel);
        lines = order.Select(i => lines[i]).ToList();
        times = order.Select(i => times[i]).ToList();
        sel = Math.Max(0, newSel);
        BuildViews();
    }

    private void Changed()
    {
        dirty = true;
        Resort();
        Refresh();
    }

    private void EditText()
    {
        Host.ShowTextEntry(L("sync.edit_line_prompt"), lines[sel], text =>
        {
            lines[sel] = text.Trim();   // vazio = linha em branco
            Changed();
        });
    }

    private double TimeForInsertedLine()
    {
        double next = sel + 1 < lines.Count ? times[sel + 1] : times[sel] + 4000;
        return (times[sel] + next) / 2;   // no meio entre esta linha e a seguinte
    }

    private void InsertAfter(string text)
    {
        double t = TimeForInsertedLine();
        lines.Insert(sel + 1, text);
        times.Insert(sel + 1, t);
        sel++;
        dirty = true;
        BuildViews();
        Refresh();
    }

    private void DeleteLine()
    {
        lines.RemoveAt(sel);
        times.RemoveAt(sel);
        sel = Math.Clamp(sel, 0, Math.Max(0, lines.Count - 1));
        dirty = true;
        BuildViews();
        Refresh();
    }

    private void MarkNow()
    {
        times[sel] = Math.Max(0, Host.PositionMs - Host.Config.LyricsSyncOffsetMs);
        Changed();
    }

    private void EditMenu()
    {
        string heading = hadWords ? L("sync.word_timing_lost") : L("sync.edit_menu_title");
        Host.ShowPopup(heading, new List<PopupItem>
        {
            new PopupItem { Label = L("sync.save"), Activate = SaveEdit },
            new PopupItem
            {
                // ← → moves every line by 0.1 s (earlier / later); A asks for an exact amount
                Label = L("sync.shift_all"),
                Value = () => ShiftText(shiftAll),
                Change = d => ShiftLines(d * 100, 0, all: true),
                Activate = () => AskShift(0, all: true),
            },
            new PopupItem
            {
                Label = L("sync.shift_from_here"),
                Value = () => ShiftText(shiftFrom),
                Change = d => ShiftLines(d * 100, sel, all: false),
                Activate = () => AskShift(sel, all: false),
            },
            new PopupItem { Label = L("sync.mark_now"), Activate = MarkNow },
            new PopupItem { Label = L("sync.insert_blank"), Activate = () => InsertAfter("") },
            new PopupItem
            {
                Label = L("sync.insert_line"),
                Activate = () => Host.ShowTextEntry(L("sync.new_line_prompt"), "", text => InsertAfter(text.Trim())),
            },
            new PopupItem { Label = L("sync.delete_line"), Activate = DeleteLine },
            new PopupItem { Label = L("sync.keep"), Activate = () => { } },
            new PopupItem { Label = L("sync.discard"), Activate = () => Host.GoBack() },
        });
    }

    private double shiftAll, shiftFrom;   // how far the lines were moved in this session (shown in the menu)

    private static string ShiftText(double ms) =>
        ms == 0 ? "0 s" : (ms > 0 ? "+" : "−") + (Math.Abs(ms) / 1000).ToString("0.0#", CultureInfo.CurrentCulture) + " s";

    /// <summary>Moves the lines' times (all of them, or from one line to the end): positive = later, negative = earlier.</summary>
    private void ShiftLines(double ms, int from, bool all)
    {
        if (ms == 0 || lines.Count == 0) return;
        for (int i = Math.Max(0, from); i < times.Count; i++)
            if (times[i] >= 0) times[i] = Math.Max(0, times[i] + ms);
        if (all) shiftAll += ms;
        else shiftFrom += ms;
        Changed();
    }

    private void AskShift(int from, bool all)
    {
        Host.ShowTextEntry(L("sync.shift_prompt"), "", text =>
        {
            string t = text.Trim().Replace(',', '.').Replace("s", "", StringComparison.OrdinalIgnoreCase).Replace('−', '-');
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && Math.Abs(seconds) < 3600)
                ShiftLines(seconds * 1000, from, all);
            else Host.ShowToast(L("sync.shift_bad"));
        });
    }

    private void SaveEdit()
    {
        if (lines.Count == 0)
        {
            Host.ShowToast(L("sync.nothing_marked"));
            return;
        }
        Save();
    }

    private void AskDiscard()
    {
        Host.ShowPopup(L("sync.edit_unsaved"), new List<PopupItem>
        {
            new PopupItem { Label = L("sync.save"), Activate = SaveEdit },
            new PopupItem { Label = L("sync.discard"), Activate = () => Host.GoBack() },
            new PopupItem { Label = L("sync.keep"), Activate = () => { } },
        });
    }

    // ================================================================ terminar e salvar

    private int MarkedCount => times.Count(t => t >= 0);
    private int MissingCount => times.Count(t => t < 0);

    /// <summary>O usuário escolhe quando terminar (as linhas sem marca ficam de fora do arquivo).</summary>
    private void FinishMenu()
    {
        if (MarkedCount == 0)
        {
            Host.ShowToast(L("sync.nothing_marked"));
            return;
        }

        string heading = MissingCount > 0 ? Host.Loc.Format("sync.finish_missing", MissingCount) : L("sync.done_title");
        Host.ShowPopup(heading, new List<PopupItem>
        {
            new PopupItem { Label = L("sync.save"), Activate = Save },
            new PopupItem { Label = L("sync.keep"), Activate = () => { } },
            new PopupItem { Label = L("sync.delete_current"), Activate = DeleteCurrentLine },
            new PopupItem { Label = L("sync.skip_forward"), Activate = () => Host.SeekTo(Math.Min(Host.DurationMs > 0 ? Host.DurationMs : double.MaxValue, Host.PositionMs + 5000)) },
            new PopupItem { Label = L("sync.redo"), Activate = Redo },
            new PopupItem { Label = L("sync.discard"), Activate = () => Host.GoBack() },
        });
    }

    private void SongEnded(bool trackChanged)
    {
        if (MarkedCount == 0) return;
        SoundService.Instance?.Play(UiSound.Close);

        List<PopupItem> items = new() { new PopupItem { Label = L("sync.save"), Activate = Save } };
        if (!trackChanged) items.Add(new PopupItem { Label = L("sync.keep"), Activate = () => { ended = false; } });
        items.Add(new PopupItem { Label = L("sync.discard"), Activate = () => Host.GoBack() });
        Host.ShowPopup(MissingCount > 0 ? Host.Loc.Format("sync.song_ended_missing", MissingCount) : L("sync.song_ended"), items);
    }

    private void Redo()
    {
        lines = originalLines.ToList();   // volta às linhas de antes de começar (as linhas em branco que você inseriu somem)
        times = Enumerable.Repeat(-1.0, lines.Count).ToList();
        index = 0;
        started = false;
        ended = false;
        BuildViews();
        Refresh();
    }

    private void Save()
    {
        try
        {
            StringBuilder sb = new();
            if (trackTitle.Length > 0) sb.AppendLine($"[ti:{trackTitle}]");
            if (artist.Length > 0) sb.AppendLine($"[ar:{artist}]");
            if (album.Length > 0) sb.AppendLine($"[al:{album}]");
            sb.AppendLine("[by:Lyra]");
            for (int i = 0; i < lines.Count; i++)
            {
                if (times[i] < 0) continue;                       // sem marca: fica de fora
                sb.AppendLine(FormatTime(times[i]) + lines[i]);   // linha em branco = só o tempo
            }

            Host.SaveEditedLyrics(url, sb.ToString().TrimEnd(), () =>
            {
                dirty = false;
                SoundService.Instance?.Play(UiSound.Success);
                Host.GoBack();
            });
        }
        catch (Exception ex)
        {
            Host.ShowToast(Host.Loc.Format("sync.save_failed", ex.Message));
            SoundService.Instance?.Play(UiSound.Error);
        }
    }

    private static string FormatTime(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(ms);
        return $"[{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}]";
    }

    private static string FormatClock(double ms)
    {
        TimeSpan t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
    }
}
