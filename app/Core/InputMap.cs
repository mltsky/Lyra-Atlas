using System.Windows.Input;

namespace HtpcPlayer.Core;

public enum InputAction
{
    Up, Down, Left, Right, Accept, Back, Menu,
    PlayPause, PrevTrack, NextTrack, SeekBack, SeekForward,
    ToggleLyrics, ToggleShuffle, CycleRepeat, ToggleFavorite, RateTrack,
    VolumeUp, VolumeDown, ToggleMute, ToggleWindowMode,
    LyricsScrollUp, LyricsScrollDown,
    GoNowPlaying, GoLibrary, GoPlaylists, GoQueue, GoSettings,
    QueueAdd, RemoveItem,
    Options, PlayNext, OpenMainMenu, ToggleBan, TrackOptions, Search, MiniPlayer, ToggleFavoriteAlbum,
    GoVideos,   // the Videos page (on an artist's page: that artist's videos)
    DesktopMode,        // the desktop mode (the window for the mouse); from it, back to the TV mode
    TvMode,             // the TV mode (from the desktop mode or the mini player)
    SearchLyricsToggle, // in a search field: search the music ↔ the lyrics
    ScanLibrary,        // the desktop mode: look for new music in the library's folders
    // the desktop mode's own (its Keys tab; not in the TV mode's Controls)
    DeskVolumeUp, DeskVolumeDown, DeskNext, DeskPrev, DeskStop, DeskShuffle, DeskRepeat, DeskUndo, DeskRedo,
    DeskSettings,       // the desktop mode: the settings panel
    // the Tools menu's items (blank until a shortcut is given in the settings' Keys tab)
    ToolMusicVideo, ToolYoutube, ToolEditPlaying, ToolGenres, ToolStats, ToolInbox, ToolConvert, ToolReviewPage,
    ToolOrganize, ToolMoveBack, ToolRemovedList, ToolChangelog,
}

/// <summary>
/// Mapa de atalhos: cada ação tem teclas e botões de controle. Os padrões podem ser trocados em
/// Configurações → Personalizar controles, e só o que mudou fica salvo no config.json.
/// Teclas são textos como "Space", "Ctrl+Left", "F2"; botões de controle são "A", "LB", "DPadUp", "RSDown"...
/// </summary>
public sealed class InputMap
{
    /// <summary>The desktop mode's own shortcuts: its Keys tab shows them, the TV mode's Controls page doesn't.</summary>
    public static readonly HashSet<InputAction> DesktopOnly = new()
    {
        InputAction.DeskVolumeUp, InputAction.DeskVolumeDown, InputAction.DeskNext, InputAction.DeskPrev, InputAction.DeskStop,
        InputAction.DeskShuffle, InputAction.DeskRepeat, InputAction.DeskUndo, InputAction.DeskRedo, InputAction.DeskSettings,
        InputAction.ToolMusicVideo, InputAction.ToolYoutube, InputAction.ToolEditPlaying, InputAction.ToolGenres, InputAction.ToolStats, InputAction.ToolInbox,
        InputAction.ToolConvert, InputAction.ToolReviewPage, InputAction.ToolOrganize, InputAction.ToolMoveBack, InputAction.ToolRemovedList, InputAction.ToolChangelog,
    };

    private static readonly Dictionary<InputAction, string[]> DefaultKeys = new()
    {
        [InputAction.Up] = new[] { "Up" },
        [InputAction.Down] = new[] { "Down" },
        [InputAction.Left] = new[] { "Left" },
        [InputAction.Right] = new[] { "Right" },
        [InputAction.Accept] = new[] { "Enter" },
        [InputAction.Back] = new[] { "Escape" },
        [InputAction.Menu] = new[] { "F2" },
        [InputAction.PlayPause] = new[] { "Space" },
        [InputAction.PrevTrack] = new[] { "PageUp" },
        [InputAction.NextTrack] = new[] { "PageDown" },
        [InputAction.SeekBack] = new[] { "Ctrl+Left" },
        [InputAction.SeekForward] = new[] { "Ctrl+Right" },
        [InputAction.ToggleLyrics] = new[] { "L" },
        [InputAction.ToggleShuffle] = new[] { "S" },
        [InputAction.CycleRepeat] = new[] { "R" },
        [InputAction.ToggleFavorite] = new[] { "F" },
        [InputAction.RateTrack] = new[] { "G" },
        [InputAction.VolumeUp] = new[] { "OemPlus", "Add" },
        [InputAction.VolumeDown] = new[] { "OemMinus", "Subtract" },
        [InputAction.ToggleMute] = new[] { "M" },
        [InputAction.ToggleWindowMode] = new[] { "F11" },
        [InputAction.LyricsScrollUp] = new[] { "Ctrl+Up" },
        [InputAction.LyricsScrollDown] = new[] { "Ctrl+Down" },
        [InputAction.GoNowPlaying] = new[] { "F1" },
        [InputAction.GoLibrary] = new[] { "F3" },
        [InputAction.GoPlaylists] = new[] { "F4" },
        [InputAction.GoQueue] = new[] { "F5" },
        [InputAction.GoSettings] = new[] { "F6" },
        [InputAction.QueueAdd] = new[] { "Q" },
        [InputAction.RemoveItem] = new[] { "Delete" },
        [InputAction.Options] = new[] { "O" },
        [InputAction.PlayNext] = new[] { "N" },
        [InputAction.OpenMainMenu] = new[] { "Tab" },
        [InputAction.ToggleBan] = new[] { "B" },
        [InputAction.TrackOptions] = new[] { "T" },
        [InputAction.Search] = new[] { "Ctrl+F", "F7" },
        [InputAction.MiniPlayer] = new[] { "F10" },
        [InputAction.ToggleFavoriteAlbum] = new[] { "Shift+F" },
        [InputAction.GoVideos] = new[] { "F8" },
        [InputAction.DesktopMode] = new[] { "F12" },
        [InputAction.SearchLyricsToggle] = new[] { "Ctrl+L" },
        [InputAction.ScanLibrary] = new[] { "F5" },   // (F5 is the queue in the TV mode; this one is the desktop mode's)
        [InputAction.DeskVolumeUp] = new[] { "Ctrl+Up" },
        [InputAction.DeskVolumeDown] = new[] { "Ctrl+Down" },
        [InputAction.DeskNext] = new[] { "Ctrl+Right" },
        [InputAction.DeskPrev] = new[] { "Ctrl+Left" },
        [InputAction.DeskStop] = new[] { "Ctrl+OemPeriod" },
        [InputAction.DeskShuffle] = new[] { "Ctrl+H" },
        [InputAction.DeskRepeat] = new[] { "Ctrl+T" },
        [InputAction.DeskUndo] = new[] { "Ctrl+Z" },
        [InputAction.DeskRedo] = new[] { "Ctrl+Alt+Z" },
        [InputAction.DeskSettings] = new[] { "Ctrl+OemComma" },
    };

    private static readonly Dictionary<InputAction, string[]> DefaultPads = new()
    {
        [InputAction.Up] = new[] { "DPadUp", "LSUp" },
        [InputAction.Down] = new[] { "DPadDown", "LSDown" },
        [InputAction.Left] = new[] { "DPadLeft", "LSLeft" },
        [InputAction.Right] = new[] { "DPadRight", "LSRight" },
        [InputAction.Accept] = new[] { "A" },
        [InputAction.Back] = new[] { "B" },
        [InputAction.Menu] = new[] { "Start" },
        [InputAction.PrevTrack] = new[] { "LB" },
        [InputAction.NextTrack] = new[] { "RB" },
        [InputAction.SeekBack] = new[] { "LT" },
        [InputAction.SeekForward] = new[] { "RT" },
        [InputAction.ToggleLyrics] = new[] { "Y" },
        [InputAction.ToggleShuffle] = new[] { "X" },
        [InputAction.CycleRepeat] = new[] { "Back" },
        [InputAction.ToggleFavorite] = new[] { "RS" },
        [InputAction.RateTrack] = new[] { "LS" },
        [InputAction.LyricsScrollUp] = new[] { "RSUp" },
        [InputAction.LyricsScrollDown] = new[] { "RSDown" },
        [InputAction.TrackOptions] = new[] { "X" },   // quadrado / X: ações da faixa (e do álbum/artista) selecionada
        [InputAction.RemoveItem] = new[] { "Y" },
        [InputAction.Options] = new[] { "Back" },
        [InputAction.Search] = new[] { "LS" },   // clique do analógico esquerdo (nas listas; no Tocando agora ele avalia)
    };

    // Se o usuário tirar a tecla de navegação de uma ação, estas continuam funcionando
    // (para ninguém ficar "trancado para fora" do menu de controles).
    private static readonly Dictionary<string, InputAction> FallbackKeys = new()
    {
        ["Up"] = InputAction.Up, ["Down"] = InputAction.Down, ["Left"] = InputAction.Left,
        ["Right"] = InputAction.Right, ["Enter"] = InputAction.Accept, ["Escape"] = InputAction.Back,
    };

    private static readonly Dictionary<string, InputAction> FallbackPads = new()
    {
        ["DPadUp"] = InputAction.Up, ["DPadDown"] = InputAction.Down, ["DPadLeft"] = InputAction.Left,
        ["DPadRight"] = InputAction.Right, ["A"] = InputAction.Accept, ["B"] = InputAction.Back,
    };

    private readonly Dictionary<InputAction, List<string>> keys = new();
    private readonly Dictionary<InputAction, List<string>> pads = new();

    public InputMap(AppConfig config)
    {
        foreach (InputAction action in Enum.GetValues<InputAction>())
        {
            keys[action] = Resolve(config.KeyBindings, action, DefaultKeys);
            pads[action] = Resolve(config.PadBindings, action, DefaultPads);
        }
    }

    private static List<string> Resolve(Dictionary<string, List<string>> overrides, InputAction action,
        Dictionary<InputAction, string[]> defaults)
    {
        if (overrides.TryGetValue(action.ToString(), out List<string>? list)) return new List<string>(list);
        return defaults.TryGetValue(action, out string[]? d) ? new List<string>(d) : new List<string>();
    }

    // ------------------------------------------------------------ consulta

    public List<InputAction> ForKey(string binding)
    {
        List<InputAction> result = keys
            .Where(kv => kv.Value.Contains(binding, StringComparer.OrdinalIgnoreCase))
            .Select(kv => kv.Key).ToList();
        if (result.Count == 0 && FallbackKeys.TryGetValue(binding, out InputAction fallback)) result.Add(fallback);
        return result;
    }

    public List<InputAction> ForPad(string button)
    {
        List<InputAction> result = pads
            .Where(kv => kv.Value.Contains(button, StringComparer.OrdinalIgnoreCase))
            .Select(kv => kv.Key).ToList();
        if (result.Count == 0 && FallbackPads.TryGetValue(button, out InputAction fallback)) result.Add(fallback);
        return result;
    }

    public IReadOnlyList<string> KeysOf(InputAction action) => keys[action];
    public IReadOnlyList<string> PadsOf(InputAction action) => pads[action];

    public string? PrimaryKey(InputAction action) => keys[action].FirstOrDefault();
    public string? PrimaryPad(InputAction action) => pads[action].FirstOrDefault();

    // ------------------------------------------------------------ edição

    /// <summary>Troca o atalho da ação. Se outra ação usava o mesmo, ela perde esse atalho (sem duplicatas).</summary>
    public void SetBinding(InputAction action, bool pad, string binding)
    {
        Dictionary<InputAction, List<string>> table = pad ? pads : keys;
        foreach (List<string> list in table.Values)
            list.RemoveAll(b => b.Equals(binding, StringComparison.OrdinalIgnoreCase));
        table[action] = new List<string> { binding };
    }

    public void ResetAction(InputAction action)
    {
        keys[action] = DefaultKeys.TryGetValue(action, out string[]? k) ? new List<string>(k) : new List<string>();
        pads[action] = DefaultPads.TryGetValue(action, out string[]? p) ? new List<string>(p) : new List<string>();
    }

    public void ResetAll()
    {
        foreach (InputAction action in Enum.GetValues<InputAction>()) ResetAction(action);
    }

    public void SaveTo(AppConfig config)
    {
        config.KeyBindings = Changed(keys, DefaultKeys);
        config.PadBindings = Changed(pads, DefaultPads);
    }

    private static Dictionary<string, List<string>> Changed(Dictionary<InputAction, List<string>> current,
        Dictionary<InputAction, string[]> defaults)
    {
        Dictionary<string, List<string>> result = new();
        foreach (KeyValuePair<InputAction, List<string>> kv in current)
        {
            string[] original = defaults.TryGetValue(kv.Key, out string[]? d) ? d : Array.Empty<string>();
            if (!kv.Value.SequenceEqual(original)) result[kv.Key.ToString()] = new List<string>(kv.Value);
        }
        return result;
    }

    // ------------------------------------------------------------ texto das teclas

    public static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System or Key.None;

    public static string KeyString(Key key, ModifierKeys modifiers)
    {
        string name = key switch
        {
            Key.Prior => "PageUp",   // Key.PageUp é o mesmo valor
            Key.Next => "PageDown",
            Key.Return => "Enter",
            _ => key.ToString(),
        };

        string prefix = "";
        if ((modifiers & ModifierKeys.Control) != 0) prefix += "Ctrl+";
        if ((modifiers & ModifierKeys.Alt) != 0) prefix += "Alt+";
        if ((modifiers & ModifierKeys.Shift) != 0) prefix += "Shift+";
        return prefix + name;
    }

    /// <summary>Texto curto para mostrar numa "tecla" desenhada: "Ctrl+Left" vira "Ctrl ←".</summary>
    public static string KeyLabel(string binding)
    {
        return string.Join(" ", binding.Split('+').Select(part => part switch
        {
            "Escape" => "Esc",
            "Left" => "←",
            "Right" => "→",
            "Up" => "↑",
            "Down" => "↓",
            "PageUp" => "PgUp",
            "PageDown" => "PgDn",
            "OemPlus" => "+",
            "OemMinus" => "-",
            "Add" => "Num+",
            "Subtract" => "Num-",
            "Return" => "Enter",
            _ when part.Length == 2 && part[0] == 'D' && char.IsDigit(part[1]) => part[1].ToString(),
            _ => part,
        }));
    }
}
