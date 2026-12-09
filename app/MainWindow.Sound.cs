using System.Windows.Threading;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Audio;

namespace HtpcPlayer;

// Settings › Sound (the app's own player): the output (VLC's, or the app's own through WASAPI shared or exclusive, ASIO,
// DirectSound, WaveOut), the device, bits, sample rate, resampling, buffer, files in memory, channels and upmix,
// cross-fades, ReplayGain and the volume curve. The TV mode's rows are here; the desktop mode has a Sound tab.
public partial class MainWindow
{
    public static readonly string[] AudioDrivers = { "vlc", "vlc_directsound", "vlc_waveout", "wasapi", "wasapi_exclusive", "asio", "directsound", "waveout" };
    public static readonly int[] AudioRates = { 0, 44100, 48000, 88200, 96000, 176400, 192000 };

    private DispatcherTimer? audioDebounce;
    private bool audioReinitPending;

    /// <summary>A sound setting changed: saved; the engine's output made again (reinit) a moment after the last change,
    /// or only the volume applied again.</summary>
    private void AudioChanged(bool reinit)
    {
        config.Save();
        audioReinitPending |= reinit;
        if (audioDebounce == null)
        {
            audioDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            audioDebounce.Tick += (_, _) =>
            {
                audioDebounce!.Stop();
                if (!IsStandalone || !connected) return;
                client.Send(new { cmd = audioReinitPending ? "audio_reconfigure" : "audio_refresh" });
                audioReinitPending = false;
            };
        }
        audioDebounce.Stop();
        audioDebounce.Start();
    }

    void Controls.Desktop.IDesktopHost.AudioChanged(bool reinit) => AudioChanged(reinit);

    /// <summary>The output's own settings: the ASIO driver's window (its buffer size, rate, outputs), or Windows' sound
    /// settings for the others (devices, their format, exclusive mode allowed).</summary>
    private void OpenAudioPanel()
    {
        if (config.AudioDriver == "asio" && IsStandalone && connected)
        {
            client.Send(new { cmd = "audio_panel" });
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("control.exe", "mmsys.cpl") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message);
        }
    }

    void Controls.Desktop.IDesktopHost.OpenAudioPanel() => OpenAudioPanel();

    /// <summary>ASIO: the driver asked what it runs at, and the sound settings set to match (the engine reports them).</summary>
    private void FindAsioSettings()
    {
        if (!IsStandalone || !connected) return;
        ShowToast(loc["sound.asio_auto_busy"]);
        client.Send(new { cmd = "audio_asio_auto" });
    }

    void Controls.Desktop.IDesktopHost.FindAsioSettings() => FindAsioSettings();

    private string DriverName(string driver) => loc["sound.driver_" + driver];

    private string DeviceName()
    {
        if (string.IsNullOrEmpty(config.AudioDevice)) return loc["sound.device_default"];
        string driver = config.AudioDriver.StartsWith("vlc", StringComparison.Ordinal) ? "wasapi" : config.AudioDriver;
        return AudioDevices.For(driver).FirstOrDefault(d => d.Id == config.AudioDevice).Name ?? config.AudioDevice;
    }

    /// <summary>The TV mode's Sound rows (Settings › Player and library › Sound).</summary>
    private void AddSoundRows()
    {
        BeginSub("sound.title");
        bool own = !config.AudioDriver.StartsWith("vlc", StringComparison.Ordinal);
        AddRow("sound.driver", () => DriverName(config.AudioDriver), d =>
        {
            config.AudioDriver = CycleOption(AudioDrivers, config.AudioDriver, d);
            config.AudioDevice = "";
            AudioChanged(true);
            RefreshSettings();
        });
        AddRow("sound.device", DeviceName, d =>
        {
            string driver = config.AudioDriver.StartsWith("vlc", StringComparison.Ordinal) ? "wasapi" : config.AudioDriver;
            List<string> ids = new() { "" };
            ids.AddRange(AudioDevices.For(driver).Select(x => x.Id));
            int at = Math.Max(0, ids.IndexOf(config.AudioDevice ?? ""));
            config.AudioDevice = ids[((at + d) % ids.Count + ids.Count) % ids.Count];
            AudioChanged(true);
        });
        AddRow("sound.panel", () => "…", null, OpenAudioPanel);
        if (config.AudioDriver == "asio") AddRow("sound.asio_auto", () => "…", null, FindAsioSettings);
        if (own)
        {
            AddRow("sound.bits", () => config.AudioBits == 32 ? loc["sound.bits_32"] : config.AudioBits + " bits", d =>
            {
                config.AudioBits = int.Parse(CycleOption(new[] { "16", "24", "32" }, config.AudioBits.ToString(), d));
                AudioChanged(true);
            });
        }
        AddRow("sound.rate", () => config.AudioSampleRate == 0 ? loc["sound.rate_auto"] : (config.AudioSampleRate / 1000.0).ToString("0.#") + " kHz", d =>
        {
            int at = Math.Max(0, Array.IndexOf(AudioRates, config.AudioSampleRate));
            config.AudioSampleRate = AudioRates[((at + d) % AudioRates.Length + AudioRates.Length) % AudioRates.Length];
            AudioChanged(true);
        });
        AddRow("sound.resample", () => loc["sound.resample_" + Math.Clamp(config.AudioResampleQuality, -1, 4)], d =>
        {
            config.AudioResampleQuality = ((config.AudioResampleQuality + 1 + d) % 6 + 6) % 6 - 1;
            AudioChanged(true);
        });
        AddRow("sound.buffer", () => config.AudioBufferMs + " ms", d =>
        {
            int[] steps = { 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000 };
            int at = Array.FindIndex(steps, s => s >= config.AudioBufferMs);
            config.AudioBufferMs = steps[Math.Clamp((at < 0 ? steps.Length - 1 : at) + d, 0, steps.Length - 1)];
            AudioChanged(true);
        });
        AddRow("sound.memory", () => OnOff(config.AudioLoadToMemory), _ =>
        {
            config.AudioLoadToMemory = !config.AudioLoadToMemory;
            AudioChanged(false);
        });
        if (own)
        {
            AddRow("sound.channels", () => loc["sound.channels_" + config.AudioChannels], d =>
            {
                config.AudioChannels = CycleOption(new[] { "auto", "stereo", "mono" }, config.AudioChannels, d);
                AudioChanged(true);
            });
            AddRow("sound.upmix", () => loc["sound.upmix_" + config.AudioUpmix.Replace(".", "")], d =>
            {
                config.AudioUpmix = CycleOption(new[] { "off", "quad", "5.1", "7.1" }, config.AudioUpmix, d);
                AudioChanged(true);
            });
            AddRow("sound.crossfade", () => config.CrossfadeSec <= 0 ? loc["value.off"] : config.CrossfadeSec.ToString("0.#") + " s", d =>
            {
                config.CrossfadeSec = Math.Clamp(Math.Round(config.CrossfadeSec + d * (config.CrossfadeSec + d < 2 ? 0.5 : 1), 1), 0, 15);
                AudioChanged(false);
            });
            AddRow("sound.crossfade_albums", () => OnOff(config.CrossfadeKeepAlbums), _ =>
            {
                config.CrossfadeKeepAlbums = !config.CrossfadeKeepAlbums;
                AudioChanged(false);
            });
            AddRow("sound.crossfade_skip", () => OnOff(config.CrossfadeOnSkip), _ =>
            {
                config.CrossfadeOnSkip = !config.CrossfadeOnSkip;
                AudioChanged(false);
            });
        }
        else AddRow("sound.own_only", () => "", null, null);
        AddRow("settings.replaygain", () => loc["value.replaygain_" + config.ReplayGain], d =>
        {
            config.ReplayGain = CycleOption(new[] { "none", "track", "album" }, config.ReplayGain, d);
            AudioChanged(true);
        });
        AddRow("sound.rg_preamp", () => (config.ReplayGainPreamp >= 0 ? "+" : "") + config.ReplayGainPreamp.ToString("0.#") + " dB", d =>
        {
            config.ReplayGainPreamp = Math.Clamp(config.ReplayGainPreamp + d, -15, 15);
            AudioChanged(true);
        });
        AddRow("sound.rg_default", () => config.ReplayGainDefault.ToString("0.#") + " dB", d =>
        {
            config.ReplayGainDefault = Math.Clamp(config.ReplayGainDefault + d, -20, 5);
            AudioChanged(true);
        });
        AddRow("sound.rg_peak", () => OnOff(config.ReplayGainPeakProtect), _ =>
        {
            config.ReplayGainPeakProtect = !config.ReplayGainPeakProtect;
            AudioChanged(true);
        });
        AddRow("sound.volume_log", () => OnOff(config.VolumeLog), _ =>
        {
            config.VolumeLog = !config.VolumeLog;
            AudioChanged(false);
        });
    }
}
