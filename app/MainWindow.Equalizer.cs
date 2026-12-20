using HtpcPlayer.Controls.Desktop;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// The equalizer: a preamp and 10 bands (60 Hz to 16 kHz), applied by the app's own player (VLC). Presets (built in and
// your own), and a preset per album that comes on by itself when the album plays (and the default one for the others).
// With MusicBee only its own equalizer's on/off reaches it.
public partial class MainWindow
{
    /// <summary>The built-in presets: preamp, then the 10 bands (dB).</summary>
    public static readonly (string Key, double[] Values)[] EqPresets =
    {
        ("flat", new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
        ("bass", new double[] { -3, 7, 6, 4, 1, 0, 0, 0, 0, 0, 0 }),
        ("treble", new double[] { -3, 0, 0, 0, 0, 0, 1, 3, 5, 6, 6 }),
        ("bass_treble", new double[] { -4, 6, 5, 2, 0, -1, 0, 2, 4, 5, 5 }),
        ("rock", new double[] { -2, 5, 3, -2, -3, -1, 2, 4, 5, 5, 5 }),
        ("pop", new double[] { -1, -1, 2, 4, 5, 3, 0, -1, -1, -1, -1 }),
        ("electronic", new double[] { -3, 6, 5, 1, 0, -2, 1, 1, 3, 5, 5 }),
        ("jazz", new double[] { -1, 3, 2, 1, 2, -1, -1, 0, 1, 2, 3 }),
        ("classical", new double[] { 0, 0, 0, 0, 0, 0, 0, -3, -3, -3, -5 }),
        ("vocal", new double[] { -1, -2, -2, 0, 3, 4, 4, 3, 1, 0, -1 }),
        ("live", new double[] { -1, -3, 0, 2, 3, 3, 3, 2, 1, 1, 1 }),
        ("soft", new double[] { 0, 2, 1, 0, -1, -1, 1, 3, 4, 5, 6 }),
        ("loudness", new double[] { -4, 6, 4, 0, 0, -2, 0, -1, 4, 6, 6 }),
    };

    public static readonly string[] EqBandNames = { "60", "170", "310", "600", "1k", "3k", "6k", "12k", "14k", "16k" };

    /// <summary>An album's key for its preset: its artist (the album artist) and its title.</summary>
    public static string EqAlbumKey(LibTrack t) =>
        ((t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.Artist) + "\u001f" + t.Album).ToLowerInvariant();

    private string? eqAlbumShown;

    /// <summary>A preset's values (built in or yours); null: none of that name.</summary>
    private double[]? EqValuesOf(string key) =>
        config.EqUserPresets.TryGetValue(key, out double[]? mine) ? mine : EqPresets.FirstOrDefault(p => p.Key == key).Values;

    /// <summary>The equalizer as set, to the player.</summary>
    private void SendEq()
    {
        if (!client.IsLocal)
        {
            client.Send(new { cmd = "set_equaliser", value = config.EqEnabled });   // (MusicBee's own)
            return;
        }
        client.Send(new { cmd = "set_eq", enabled = config.EqEnabled, preamp = config.EqPreamp, bands = config.EqBands, balance = config.AudioBalance });
    }

    /// <summary>A song started: its album's preset (or the default one), when switching by album is on.</summary>
    private void EqForTrack()
    {
        if (!config.EqEnabled || !config.EqAuto || state.Track == null) return;
        LibTrack? t = library.Find(state.Track.Url);
        if (t == null) return;
        string album = EqAlbumKey(t);
        if (album == eqAlbumShown) return;
        eqAlbumShown = album;
        string preset = config.EqAlbumPresets.TryGetValue(album, out string? p) ? p : config.EqDefaultPreset;
        if (preset.Length == 0 || preset == config.EqPreset || EqValuesOf(preset) is not double[] values) return;
        LoadEqPreset(preset, values);
        SendEq();
        desktopWindow?.OnEqChanged();
    }

    private void LoadEqPreset(string key, double[] values)
    {
        config.EqPreset = key;
        config.EqPreamp = values.Length > 0 ? values[0] : 0;
        config.EqBands = Enumerable.Range(0, 10).Select(i => i + 1 < values.Length ? values[i + 1] : 0).ToArray();
    }

    // ---- the TV mode's and the mini player's equalizer: a menu (↑↓ choose, ←→ change)

    /// <summary>The equalizer as menu lines: on/off, the preset, by album, the preamp and the 10 bands.</summary>
    List<Controls.PopupItem> Screens.IScreenHost.EqualizerItems()
    {
        static string Db(double v) => (v > 0 ? "+" : v < 0 ? "−" : "") + Math.Abs(v).ToString("0") + " dB";
        // (a little bar: where the slider would be, from −12 to +12)
        static string Bar(double v)
        {
            int at = (int)Math.Round((Math.Clamp(v, -12, 12) + 12) / 24 * 12);
            return new string('─', at) + "●" + new string('─', 12 - at) + "   " + Db(v);
        }
        void Changed()
        {
            config.EqPreset = "";   // (moved by hand: no preset now)
            SendEq();
            desktopWindow?.OnEqChanged();
            eqSave.Stop();
            eqSave.Start();
        }
        List<string> keys = ((IDesktopHost)this).EqPresetKeys.ToList();
        string PresetName() => config.EqPreset.Length == 0 ? loc["eq.custom"] : ((IDesktopHost)this).EqPresetName(config.EqPreset);
        List<Controls.PopupItem> items = new()
        {
            new Controls.PopupItem
            {
                Label = loc["eq.title"], Value = () => OnOff(config.EqEnabled), KeepOpen = true,
                Change = _ => { config.EqEnabled = !config.EqEnabled; SendEq(); desktopWindow?.OnEqChanged(); config.Save(); },
                Activate = () => { config.EqEnabled = !config.EqEnabled; SendEq(); desktopWindow?.OnEqChanged(); config.Save(); },
            },
        };
        if (!client.IsLocal) return items;   // (MusicBee: only its own equalizer's switch)
        void StepPreset(int d)
        {
            if (keys.Count == 0) return;
            int i = keys.IndexOf(config.EqPreset);
            i = i < 0 ? (d > 0 ? 0 : keys.Count - 1) : (i + d + keys.Count) % keys.Count;
            ((IDesktopHost)this).LoadEqPreset(keys[i]);
            if (!config.EqEnabled) { config.EqEnabled = true; SendEq(); }
            desktopWindow?.OnEqChanged();
        }
        items.Add(new Controls.PopupItem { Label = loc["eq.preset"], Value = () => "‹  " + PresetName() + "  ›", KeepOpen = true, Change = StepPreset, Activate = () => StepPreset(1) });
        items.Add(new Controls.PopupItem
        {
            Label = loc["eq.auto"], Value = () => OnOff(config.EqAuto), KeepOpen = true, Detail = loc["eq.auto_help"],
            Change = _ => { config.EqAuto = !config.EqAuto; eqAlbumShown = null; config.Save(); },
            Activate = () => { config.EqAuto = !config.EqAuto; eqAlbumShown = null; config.Save(); },
        });
        if (((IDesktopHost)this).EqAlbumPlaying is { } playing)
        {
            string albumKey = playing.Key, albumName = playing.Name;
            items.Add(new Controls.PopupItem
            {
                Label = loc.Format("eq.this_album", albumName).TrimEnd(':'),
                Value = () => config.EqAlbumPresets.TryGetValue(albumKey, out string? p) ? ((IDesktopHost)this).EqPresetName(p) : loc["eq.none"],
                KeepOpen = true,
                Detail = loc["eq.album_help"],
                // (← →: none ⇄ the current preset)
                Change = _ => ((IDesktopHost)this).SetAlbumEqPreset(albumKey, config.EqAlbumPresets.ContainsKey(albumKey) || config.EqPreset.Length == 0 ? null : config.EqPreset),
                Activate = () => ((IDesktopHost)this).SetAlbumEqPreset(albumKey, config.EqAlbumPresets.ContainsKey(albumKey) || config.EqPreset.Length == 0 ? null : config.EqPreset),
            });
        }
        items.Add(new Controls.PopupItem
        {
            Label = loc["eq.preamp"], Value = () => Bar(config.EqPreamp), KeepOpen = true,
            Change = d => { config.EqPreamp = Math.Clamp(Math.Round(config.EqPreamp) + d, -12, 12); Changed(); },
            Activate = () => { config.EqPreamp = 0; Changed(); },
        });
        for (int band = 0; band < 10; band++)
        {
            int b = band;
            items.Add(new Controls.PopupItem
            {
                Label = EqBandNames[b] + " Hz", Value = () => Bar(config.EqBands.Length > b ? config.EqBands[b] : 0), KeepOpen = true,
                Change = d =>
                {
                    if (config.EqBands.Length < 10) config.EqBands = config.EqBands.Concat(new double[10 - config.EqBands.Length]).ToArray();
                    config.EqBands[b] = Math.Clamp(Math.Round(config.EqBands[b]) + d, -12, 12);
                    if (!config.EqEnabled) config.EqEnabled = true;
                    Changed();
                },
                Activate = () => { if (config.EqBands.Length > b) config.EqBands[b] = 0; Changed(); },   // (A: back to 0)
            });
        }
        return items;
    }

    void Screens.IScreenHost.SaveEqualizer() => config.Save();
    void Screens.IScreenHost.SaveConfig() => config.Save();

    // (the sliders moved by ←→ are kept a moment after the last press, not on each)
    private System.Windows.Threading.DispatcherTimer? eqSaveTimer;
    private System.Windows.Threading.DispatcherTimer eqSave
    {
        get
        {
            if (eqSaveTimer == null)
            {
                eqSaveTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
                eqSaveTimer.Tick += (_, _) => { eqSaveTimer.Stop(); config.Save(); };
            }
            return eqSaveTimer;
        }
    }

    /// <summary>The TV mode's equalizer (from the song playing's options).</summary>
    private void OpenEqualizerMenu() => menuPopup.Show(loc["eq.title"], ((Screens.IScreenHost)this).EqualizerItems());

    // ---- for the desktop mode's equalizer

    bool IDesktopHost.EqBandsWork => client.IsLocal;

    IReadOnlyList<string> IDesktopHost.EqPresetKeys => EqPresets.Select(p => p.Key).Concat(config.EqUserPresets.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase)).ToList();

    string IDesktopHost.EqPresetName(string key) => EqPresets.Any(p => p.Key == key) ? loc["eq.preset_" + key] : key;

    void IDesktopHost.ApplyEq() => SendEq();

    void IDesktopHost.LoadEqPreset(string key)
    {
        if (EqValuesOf(key) is not double[] values) return;
        LoadEqPreset(key, values);
        SendEq();
        config.Save();
    }

    void IDesktopHost.SaveEqPreset(string name)
    {
        config.EqUserPresets[name] = new[] { config.EqPreamp }.Concat(config.EqBands).ToArray();
        config.EqPreset = name;
        config.Save();
    }

    void IDesktopHost.DeleteEqPreset(string name)
    {
        config.EqUserPresets.Remove(name);
        foreach (string album in config.EqAlbumPresets.Where(kv => kv.Value == name).Select(kv => kv.Key).ToList()) config.EqAlbumPresets.Remove(album);
        if (config.EqPreset == name) config.EqPreset = "";
        if (config.EqDefaultPreset == name) config.EqDefaultPreset = "";
        config.Save();
    }

    /// <summary>The album playing's key and name (null: nothing from the library playing).</summary>
    (string Key, string Name)? IDesktopHost.EqAlbumPlaying
    {
        get
        {
            if (state.Track == null || library.Find(state.Track.Url) is not LibTrack t || t.Album.Length == 0) return null;
            return (EqAlbumKey(t), t.Album);
        }
    }

    void IDesktopHost.SetAlbumEqPreset(string albumKey, string? preset)
    {
        if (preset == null) config.EqAlbumPresets.Remove(albumKey);
        else config.EqAlbumPresets[albumKey] = preset;
        eqAlbumShown = null;
        config.Save();
    }
}
