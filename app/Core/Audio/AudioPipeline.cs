using System.Runtime.InteropServices;
using LibVLCSharp.Shared;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HtpcPlayer.Core.Audio;

/// <summary>The sound settings the app's own output uses (taken from the config when the output opens).</summary>
public sealed record AudioSettings(
    string Driver,          // wasapi | wasapi_exclusive | asio | directsound | waveout ("vlc": VLC's own output, not this)
    string Device,          // "" = the default device (ASIO: the first driver)
    int Bits,               // 16 | 24 | 32 (32: floating point)
    int SampleRate,         // 0 = each song's own (exclusive / ASIO) or the device's (shared); or a fixed rate
    int BufferMs,           // how far ahead the sound is kept (and the device's latency)
    string Channels,        // auto (the song's) | stereo | mono
    string Upmix)           // off | quad | 5.1 | 7.1 (stereo and mono songs spread over more speakers)
{
    public static AudioSettings From(AppConfig c) => new(
        c.AudioDriver, c.AudioDevice ?? "", c.AudioBits is 16 or 24 or 32 ? c.AudioBits : 32,
        Math.Clamp(c.AudioSampleRate, 0, 384000), Math.Clamp(c.AudioBufferMs, 40, 4000), c.AudioChannels, c.AudioUpmix);

    public bool Exclusive => Driver is "wasapi_exclusive" or "asio";
    public int UpmixChannels => Upmix switch { "quad" => 4, "5.1" => 6, "7.1" => 8, _ => 0 };
}

/// <summary>
/// The app's own sound output, in place of VLC's: VLC decodes (and applies the equalizer, the ReplayGain, the
/// resampling), its sound comes here (as 16-bit samples, which VLC 3 always gives; made floating point here) and goes out through the driver chosen —
/// WASAPI shared or exclusive, ASIO, DirectSound or WaveOut — at 16, 24 or 32 bits, after the app's own volume,
/// cross-fades (two players mixed) and upmixing. Each VLC player is a "deck"; the mixer adds the decks.
/// The output's format (rate, channels) is set when it opens; with "each song's own rate" (exclusive / ASIO) it opens
/// again when a song needs another rate and nothing else is playing.
/// </summary>
public sealed class AudioPipeline : IDisposable
{
    private readonly AudioSettings settings;
    private readonly object gate = new();
    private readonly List<Deck> decks = new();
    private IWavePlayer? output;
    private Mixer? mixer;
    public int Rate { get; private set; }
    public int OutChannels { get; private set; }
    public string? Error { get; private set; }

    /// <summary>The volume (already shaped by the volume curve) and the mute: applied after the mix.</summary>
    public float Volume { get; set; } = 1;
    public bool Mute { get; set; }

    /// <summary>Left (-1) to right (+1): the side away from it is turned down; 0 leaves both as they are.</summary>
    public float Balance { get; set; }

    /// <summary>A fade finished on a player that was fading out (the engine stops it).</summary>
    public event Action<MediaPlayer>? FadedOut;

    public AudioPipeline(AudioSettings settings) => this.settings = settings;

    // ================================================================ the decks (one per VLC player)

    private sealed class Chunk
    {
        public float[] Data = Array.Empty<float>();
        public int Channels;
        public int Pos;   // in samples (not frames)
    }

    private sealed class Deck
    {
        public MediaPlayer Player = null!;
        public readonly Queue<Chunk> Chunks = new();
        public long BufferedFrames;
        public int Channels = 2;          // what VLC gives this deck
        public bool Paused;
        public bool Primed;               // enough is buffered to start (after an empty buffer)
        public bool ExpectFlush;          // a seek is coming: VLC's flush clears the buffer
        public float Gain = 1, GainTarget = 1, GainStep;
        public bool StopWhenFaded;
        public bool Arrived;              // VLC's sound came since the last song started (for the log)
        public int FormatRate, FormatChannels;   // what VLC was told to give
    }

    /// <summary>A VLC player's sound comes here from now on.</summary>
    public void Attach(MediaPlayer player)
    {
        Deck d = new() { Player = player };
        Register(d, 48000, 2);
        lock (gate) decks.Add(d);
    }

    /// <summary>VLC's format for a player, then its callbacks (set again: that makes VLC take the format now; it may
    /// read it only when its sound output is made, which setting the callbacks does).</summary>
    private void Register(Deck d, int rate, int channels)
    {
        MediaPlayer player = d.Player;
        // (VLC 3's memory output gives 16-bit samples only, whatever format is asked: "S16N", read as such — reading
        // them as 32-bit floats read twice the memory VLC gave, which sounded wrong and ended the app a few seconds in)
        player.SetAudioFormat("S16N", (uint)rate, (uint)channels);
        // (LibVLCSharp keeps the callbacks alive while they're set)
        // (VLC calls these on its own threads: an exception there would end the app, so none gets out; the channels are
        // the ones VLC was told here, never a later setting's)
        player.SetAudioCallbacks(
            (_, samples, count, _) =>
            {
                try { OnSamples(d, samples, count, channels); }
                catch (Exception ex) { Fault("samples", ex); }
            },
            (_, _) => { try { lock (gate) d.Paused = true; } catch { /* never out */ } },
            (_, _) => { try { lock (gate) d.Paused = false; } catch { /* never out */ } },
            (_, _) =>
            {
                try
                {
                    lock (gate)
                    {
                        if (!d.ExpectFlush) return;   // (a song changing: its last moments still play, the next follows them)
                        d.ExpectFlush = false;
                        Clear(d);
                    }
                }
                catch { /* never out */ }
            },
            _ => { });
        d.FormatRate = rate;
        d.FormatChannels = channels;
    }

    private Deck? DeckOf(MediaPlayer p)
    {
        lock (gate) return decks.FirstOrDefault(d => ReferenceEquals(d.Player, p));
    }

    private static void Clear(Deck d)
    {
        d.Chunks.Clear();
        d.BufferedFrames = 0;
        d.Primed = false;
    }

    private int faults;

    private void Fault(string where, Exception ex)
    {
        if (Interlocked.Increment(ref faults) <= 5) CrashLog.Mark("sound: " + where + ": " + ex.GetType().Name + ": " + ex.Message);
    }

    private void OnSamples(Deck d, IntPtr samples, uint count, int channels)
    {
        int n = (int)count * channels;
        if (n <= 0) return;
        short[] pcm = new short[n];
        Marshal.Copy(samples, pcm, 0, n);
        float[] data = new float[n];
        for (int i = 0; i < n; i++) data[i] = pcm[i] / 32768f;
        if (!d.Arrived)
        {
            d.Arrived = true;
            CrashLog.Mark($"sound: VLC's sound arrives ({count} frames, {channels} ch, {Rate} Hz)");
        }
        lock (gate)
        {
            d.Chunks.Enqueue(new Chunk { Data = data, Channels = channels });
            d.BufferedFrames += count;
            // (the device slower than VLC for a long time: the oldest sound goes, so the delay doesn't grow)
            long max = (long)Rate * Math.Max(1, settings.BufferMs * 4) / 1000 + Rate;
            while (d.BufferedFrames > max && d.Chunks.Count > 1)
            {
                Chunk old = d.Chunks.Dequeue();
                d.BufferedFrames -= (old.Data.Length - old.Pos) / Math.Max(1, old.Channels);
            }
        }
    }

    /// <summary>
    /// Before a song plays on a player: the format VLC gives it (this output's rate; its channels), the output opened
    /// (again, with another rate or channels, when the song needs it and nothing else plays). False: no output.
    /// </summary>
    public bool Prepare(MediaPlayer player, int songRate, int songChannels)
    {
        Deck? d = DeckOf(player);
        if (d == null) return false;
        int rate = songRate > 0 ? songRate : 44100;
        int channels = Math.Clamp(songChannels > 0 ? songChannels : 2, 1, 8);
        int wantRate = settings.SampleRate > 0 ? settings.SampleRate : rate;
        int upmix = settings.UpmixChannels;
        int wantOut = settings.Channels switch
        {
            "mono" => 1,
            "stereo" => upmix > 0 ? upmix : 2,
            _ => channels <= 2 && upmix > 0 ? upmix : Math.Max(2, channels),
        };
        bool othersPlaying;
        lock (gate) othersPlaying = decks.Any(x => !ReferenceEquals(x, d) && x.BufferedFrames > 0 && !x.Paused);
        bool reopen = output == null
            || (!othersPlaying && settings.Exclusive && settings.SampleRate == 0 && wantRate != Rate)
            || (!othersPlaying && wantOut != OutChannels);
        if (reopen && !Open(wantRate, wantOut)) return false;
        // what VLC gives: the output's rate (VLC resamples), and the song's channels when they're upmixed here
        int vlcChannels = OutChannels == 1 ? 1 : channels <= 2 && OutChannels > 2 ? 2 : Math.Min(channels, OutChannels);
        lock (gate)
        {
            d.Channels = vlcChannels;
            d.Paused = false;
            d.Arrived = false;
        }
        if (d.FormatRate != Rate || d.FormatChannels != vlcChannels) Register(d, Rate, vlcChannels);
        _ = System.Threading.Tasks.Task.Delay(5000).ContinueWith(_ =>
        {
            if (!d.Arrived && output != null) CrashLog.Mark("sound: nothing came from VLC in 5 s (the song may not have started)");
        });
        return true;
    }

    // ================================================================ the output

    private bool Open(int rate, int channels)
    {
        CloseOutput();
        try
        {
            // the shared modes take the device's own rate when no rate is chosen (Windows would resample anyway)
            if (settings.Driver == "wasapi" && settings.SampleRate == 0 && DeviceMixRate() is int mixRate) rate = mixRate;
            Rate = rate;
            OutChannels = channels;
            mixer = new Mixer(this, rate, channels);
            IWaveProvider wave = settings.Bits switch
            {
                16 => new SampleToWaveProvider16(mixer),
                24 when settings.Driver != "asio" => new SampleToWaveProvider24(mixer),
                _ => new SampleToWaveProvider(mixer),
            };
            if (settings.Driver == "asio") output = StaAsio.Start(settings.Device, rate, mixer, settings.Bits);   // (ASIO wants an STA thread)
            else
            {
                output = CreateOutput(rate, channels);
                output.Init(wave);
                output.Play();
            }
            Error = null;
            CrashLog.Mark($"sound: {settings.Driver} {(settings.Device.Length > 0 ? settings.Device : "default")} · {rate} Hz · {channels} ch · {settings.Bits} bits · {settings.BufferMs} ms");
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            CrashLog.Mark("sound: the output didn't open (" + settings.Driver + "): " + ex.Message);
            CloseOutput();
            return false;
        }
    }

    private int? DeviceMixRate()
    {
        try
        {
            using MMDevice? device = FindMmDevice();
            return device?.AudioClient.MixFormat.SampleRate;
        }
        catch
        {
            return null;
        }
    }

    private MMDevice? FindMmDevice()
    {
        using MMDeviceEnumerator devices = new();
        if (settings.Device.Length > 0)
        {
            try { return devices.GetDevice(settings.Device); }
            catch { /* gone: the default one */ }
        }
        return devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    private IWavePlayer CreateOutput(int rate, int channels)
    {
        int latency = Math.Clamp(settings.BufferMs / 2, 20, 1000);
        switch (settings.Driver)
        {
            case "wasapi":
            case "wasapi_exclusive":
                {
                    MMDevice device = FindMmDevice() ?? throw new InvalidOperationException("no sound device");
                    AudioClientShareMode mode = settings.Driver == "wasapi_exclusive" ? AudioClientShareMode.Exclusive : AudioClientShareMode.Shared;
                    return new WasapiOut(device, mode, true, latency);
                }
            case "directsound":
                {
                    Guid guid = DirectSoundOut.DSDEVID_DefaultPlayback;
                    if (settings.Device.Length > 0 && Guid.TryParse(settings.Device, out Guid chosen)) guid = chosen;
                    return new DirectSoundOut(guid, latency);
                }
            default:
                {
                    WaveOutEvent wave = new() { DesiredLatency = latency, NumberOfBuffers = 3 };
                    if (settings.Device.Length > 0)
                        for (int i = 0; i < WaveOut.DeviceCount; i++)
                            if (WaveOut.GetCapabilities(i).ProductName == settings.Device) wave.DeviceNumber = i;
                    return wave;
                }
        }
    }

    private void CloseOutput()
    {
        IWavePlayer? o = output;
        output = null;
        if (o == null) return;
        try { o.Stop(); } catch { /* closing */ }
        try { o.Dispose(); } catch { /* closing */ }
        lock (gate)
            foreach (Deck d in decks) Clear(d);
    }

    // ================================================================ what the engine asks

    /// <summary>How much of a player's sound is waiting here (ms): what is heard is that much behind VLC's time.</summary>
    public double BufferedMs(MediaPlayer player)
    {
        Deck? d = DeckOf(player);
        if (d == null || Rate <= 0) return 0;
        lock (gate) return d.BufferedFrames * 1000.0 / Rate + Math.Clamp(settings.BufferMs / 2, 20, 1000) * 0.5;
    }

    /// <summary>A seek: the sound waiting is dropped when VLC flushes.</summary>
    public void ExpectFlush(MediaPlayer player)
    {
        Deck? d = DeckOf(player);
        if (d != null) lock (gate) d.ExpectFlush = true;
    }

    /// <summary>A player stopped: its sound waiting is dropped (and its fade).</summary>
    public void Drop(MediaPlayer player)
    {
        Deck? d = DeckOf(player);
        if (d == null) return;
        lock (gate)
        {
            Clear(d);
            d.Gain = d.GainTarget = 1;
            d.GainStep = 0;
            d.StopWhenFaded = false;
        }
    }

    /// <summary>A player's sound goes to silence over ms (then the engine is told, to stop it).</summary>
    public void FadeOut(MediaPlayer player, double ms) => Fade(player, 1, 0, ms, stop: true);

    /// <summary>A player's sound comes up from silence over ms.</summary>
    public void FadeIn(MediaPlayer player, double ms) => Fade(player, 0, 1, ms, stop: false);

    private void Fade(MediaPlayer player, float from, float to, double ms, bool stop)
    {
        Deck? d = DeckOf(player);
        if (d == null) return;
        lock (gate)
        {
            if (!stop) d.Gain = from;   // (a fade out goes from where it is)
            d.GainTarget = to;
            double frames = Math.Max(1, ms * Math.Max(1, Rate) / 1000.0);
            d.GainStep = (float)(Math.Abs(to - d.Gain) / frames);
            d.StopWhenFaded = stop;
        }
    }

    /// <summary>The driver's own settings window (ASIO). False: not ASIO (Windows' sound settings are for the others).</summary>
    public bool ShowDriverPanel()
    {
        if (settings.Driver != "asio") return false;
        if (output is StaAsio running) running.ShowPanel();
        else StaAsio.ShowPanelAlone(settings.Device);
        return true;
    }

    /// <summary>Exclusive drivers (WASAPI exclusive, ASIO) hold the device: let go of it while paused, so a video (or
    /// any other app) has sound.</summary>
    public void Release()
    {
        if (settings.Exclusive) CloseOutput();
    }

    /// <summary>After Release: the device taken again (the same format).</summary>
    public void Reopen()
    {
        if (output == null && Rate > 0) Open(Rate, OutChannels);
    }

    public void Dispose()
    {
        CloseOutput();
        lock (gate) decks.Clear();
    }

    // ================================================================ the mix (on the output's thread)

    private sealed class Mixer : ISampleProvider
    {
        private readonly AudioPipeline owner;
        private float[] scratch = Array.Empty<float>();
        public WaveFormat WaveFormat { get; }

        public Mixer(AudioPipeline owner, int rate, int channels)
        {
            this.owner = owner;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            try
            {
                return ReadMix(buffer, offset, count);
            }
            catch (Exception ex)
            {
                // (the output's thread must never see an exception: silence instead, noted in trace.log)
                owner.Fault("mix", ex);
                Array.Clear(buffer, offset, count);
                return count;
            }
        }

        private int ReadMix(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            int outCh = WaveFormat.Channels;
            int frames = count / outCh;
            List<MediaPlayer>? faded = null;
            lock (owner.gate)
            {
                long prime = (long)owner.Rate * Math.Clamp(owner.settings.BufferMs / 2, 20, 2000) / 1000;
                foreach (Deck d in owner.decks)
                {
                    if (d.Paused) continue;
                    if (!d.Primed)
                    {
                        if (d.BufferedFrames < prime) continue;   // (waiting for enough before starting: no crackles)
                        d.Primed = true;
                    }
                    int done = 0;
                    while (done < frames && d.Chunks.Count > 0)
                    {
                        Chunk c = d.Chunks.Peek();
                        int inCh = Math.Max(1, c.Channels);
                        int available = (c.Data.Length - c.Pos) / inCh;
                        int take = Math.Min(available, frames - done);
                        for (int f = 0; f < take; f++)
                        {
                            // the fade: a little each frame
                            if (d.Gain != d.GainTarget)
                            {
                                d.Gain = d.Gain < d.GainTarget ? Math.Min(d.GainTarget, d.Gain + d.GainStep) : Math.Max(d.GainTarget, d.Gain - d.GainStep);
                            }
                            float g = d.Gain;
                            int src = c.Pos + f * inCh;
                            int dst = offset + (done + f) * outCh;
                            Spread(c.Data, src, inCh, buffer, dst, outCh, g);
                        }
                        c.Pos += take * inCh;
                        done += take;
                        d.BufferedFrames -= take;
                        if (c.Pos >= c.Data.Length) d.Chunks.Dequeue();
                    }
                    if (done < frames && d.Chunks.Count == 0) d.Primed = false;   // ran dry: wait to fill again
                    if (d.StopWhenFaded && d.Gain <= 0.0001f)
                    {
                        d.StopWhenFaded = false;
                        Clear(d);
                        (faded ??= new()).Add(d.Player);
                    }
                }
            }
            float master = owner.Mute ? 0 : owner.Volume;
            if (master != 1)
                for (int i = offset; i < offset + count; i++) buffer[i] *= master;
            float balance = owner.Balance;
            if (balance != 0 && outCh >= 2)
            {
                float leftGain = balance > 0 ? 1 - balance : 1, rightGain = balance < 0 ? 1 + balance : 1;
                for (int i = offset; i + outCh <= offset + count; i += outCh)
                {
                    buffer[i] *= leftGain;
                    buffer[i + 1] *= rightGain;
                }
            }
            try { AudioSpectrum.Feed(buffer, offset, count, outCh, WaveFormat.SampleRate); }
            catch { /* (the visualizer: not the sound's problem) */ }
            if (faded != null)
                foreach (MediaPlayer p in faded)
                {
                    try { owner.FadedOut?.Invoke(p); } catch { /* the engine's post */ }
                }
            return count;
        }

        /// <summary>One frame from the song's channels to the output's: as it is, downmixed, or upmixed.</summary>
        private static void Spread(float[] src, int s, int inCh, float[] dst, int d, int outCh, float g)
        {
            if (inCh == outCh)
            {
                for (int c = 0; c < outCh; c++) dst[d + c] += src[s + c] * g;
                return;
            }
            float l = src[s], r = inCh > 1 ? src[s + 1] : src[s];
            if (outCh == 1)
            {
                float sum = 0;
                for (int c = 0; c < inCh; c++) sum += src[s + c];
                dst[d] += sum / inCh * g;
                return;
            }
            if (inCh > outCh)
            {
                // more channels than speakers (VLC downmixes before; this is the safety net): the first ones kept
                for (int c = 0; c < outCh; c++) dst[d + c] += src[s + c] * g;
                return;
            }
            // upmix (stereo / mono to quad, 5.1, 7.1): fronts as they are, the centre the middle, the rest softer
            float mid = (l + r) * 0.5f;
            switch (outCh)
            {
                case 2:
                    dst[d] += l * g;
                    dst[d + 1] += r * g;
                    break;
                case 4:   // FL FR RL RR
                    dst[d] += l * g;
                    dst[d + 1] += r * g;
                    dst[d + 2] += (l * 0.7f - r * 0.2f) * g;
                    dst[d + 3] += (r * 0.7f - l * 0.2f) * g;
                    break;
                case 6:   // FL FR FC LFE SL SR
                    dst[d] += l * g;
                    dst[d + 1] += r * g;
                    dst[d + 2] += mid * 0.7f * g;
                    dst[d + 3] += mid * 0.5f * g;
                    dst[d + 4] += (l * 0.7f - r * 0.2f) * g;
                    dst[d + 5] += (r * 0.7f - l * 0.2f) * g;
                    break;
                case 8:   // FL FR FC LFE BL BR SL SR
                    dst[d] += l * g;
                    dst[d + 1] += r * g;
                    dst[d + 2] += mid * 0.7f * g;
                    dst[d + 3] += mid * 0.5f * g;
                    dst[d + 4] += (l * 0.6f - r * 0.2f) * g;
                    dst[d + 5] += (r * 0.6f - l * 0.2f) * g;
                    dst[d + 6] += l * 0.7f * g;
                    dst[d + 7] += r * 0.7f * g;
                    break;
                default:
                    dst[d] += l * g;
                    dst[d + 1] += r * g;
                    break;
            }
        }
    }
}

/// <summary>
/// ASIO's output on a thread of its own (an STA thread, as ASIO drivers want): made, started, stopped and let go there.
/// Stands for it as the output (Stop / Dispose end the thread).
/// </summary>
internal sealed class StaAsio : IWavePlayer
{
    private readonly ManualResetEventSlim stop = new(false);
    private readonly System.Collections.Concurrent.BlockingCollection<Action> jobs = new();
    private Thread? thread;
    private AsioOut? asio;
    public float Volume { get; set; } = 1;
    public PlaybackState PlaybackState => asio?.PlaybackState ?? PlaybackState.Stopped;
    public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    private static string DriverName(string device)
    {
        string[] names = AsioOut.GetDriverNames();
        if (names.Length == 0) throw new InvalidOperationException("no ASIO driver installed");
        return names.Contains(device) ? device : names[0];
    }

    /// <summary>The ASIO output started on its thread: the format chosen first, then 32-bit float, then 16-bit (drivers
    /// take some and not others: "Not a supported conversion").</summary>
    public static StaAsio Start(string device, int rate, ISampleProvider mix, int bits)
    {
        StaAsio me = new();
        Exception? error = null;
        using ManualResetEventSlim ready = new(false);
        me.thread = new Thread(() =>
        {
            try
            {
                string name = DriverName(device);
                List<Func<IWaveProvider>> tries = new();
                if (bits == 16) tries.Add(() => new SampleToWaveProvider16(mix));
                tries.Add(() => new SampleToWaveProvider(mix));
                if (bits != 16) tries.Add(() => new SampleToWaveProvider16(mix));
                Exception? last = null;
                foreach (Func<IWaveProvider> make in tries)
                {
                    try
                    {
                        me.asio = new AsioOut(name);
                        if (!me.asio.IsSampleRateSupported(rate))
                            throw new InvalidOperationException($"the ASIO driver doesn't play {rate} Hz: choose a sample rate in the sound settings, or Find the best settings");
                        IWaveProvider wave = make();
                        me.asio.Init(wave);
                        me.OutputWaveFormat = wave.WaveFormat;
                        me.asio.Play();
                        last = null;
                        break;
                    }
                    catch (InvalidOperationException) { throw; }
                    catch (Exception ex)
                    {
                        last = ex;
                        try { me.asio?.Dispose(); } catch { /* next */ }
                        me.asio = null;
                    }
                }
                if (last != null) throw last;
            }
            catch (Exception ex)
            {
                error = ex;
            }
            ready.Set();
            // (its jobs, such as the driver's own settings window, run here, on its thread)
            while (error == null && !me.stop.IsSet)
            {
                if (me.jobs.TryTake(out Action? job, 100))
                {
                    try { job(); } catch (Exception ex) { CrashLog.Mark("sound: ASIO: " + ex.Message); }
                }
            }
            try { me.asio?.Stop(); } catch { /* stopping */ }
            try { me.asio?.Dispose(); } catch { /* stopping */ }
            me.PlaybackStopped?.Invoke(me, new StoppedEventArgs());
        }) { IsBackground = true, Name = "ASIO output" };
        me.thread.SetApartmentState(ApartmentState.STA);
        me.thread.Start();
        ready.Wait(TimeSpan.FromSeconds(10));
        if (error != null) throw error;
        return me;
    }

    /// <summary>What an ASIO driver says about itself (its current rate, the rates it takes, its buffer, its sample type).</summary>
    public sealed record Info(string Name, int CurrentRate, int[] Rates, int BufferFrames, int Outputs, string SampleType);

    /// <summary>The driver asked (on an STA thread of its own; the app's ASIO output must be closed first: drivers take
    /// one user at a time). Null: no driver, or it didn't answer.</summary>
    public static Info? Probe(string device)
    {
        Info? found = null;
        Thread t = new(() =>
        {
            try
            {
                string name = DriverName(device);
                using AsioOut a = new(name);
                int[] rates = new[] { 44100, 48000, 88200, 96000, 176400, 192000 }.Where(r => { try { return a.IsSampleRateSupported(r); } catch { return false; } }).ToArray();
                int current = 0, buffer = 0;
                string type = "?";
                try
                {
                    // (NAudio keeps these inside: its driver object's capabilities, read by reflection)
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                    object? ext = typeof(AsioOut).GetField("driver", flags)?.GetValue(a);
                    object? caps = ext?.GetType().GetProperty("Capabilities", flags)?.GetValue(ext);
                    if (caps != null)
                    {
                        object? Get(string n) => caps.GetType().GetField(n, flags)?.GetValue(caps) ?? caps.GetType().GetProperty(n, flags)?.GetValue(caps);
                        current = (int)Math.Round(Convert.ToDouble(Get("SampleRate") ?? 0.0));
                        buffer = Convert.ToInt32(Get("BufferPreferredSize") ?? 0);
                        if (Get("OutputChannelInfos") is Array outs && outs.Length > 0 && outs.GetValue(0) is object first)
                            type = Convert.ToString(first.GetType().GetField("type", flags)?.GetValue(first) ?? first.GetType().GetProperty("Type", flags)?.GetValue(first)) ?? "?";
                    }
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("sound: ASIO details not read: " + ex.Message);
                }
                found = new Info(name, current, rates, buffer, a.DriverOutputChannelCount, type);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("sound: ASIO probe: " + ex.Message);
            }
        }) { IsBackground = true, Name = "ASIO probe" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(8000);
        return found;
    }

    /// <summary>The driver's own settings window (buffer size, sample rate, outputs...).</summary>
    public void ShowPanel() => jobs.Add(() => asio?.ShowControlPanel());

    /// <summary>The driver's settings window while the app isn't playing through it.</summary>
    public static void ShowPanelAlone(string device)
    {
        Thread t = new(() =>
        {
            try
            {
                using AsioOut a = new(DriverName(device));
                a.ShowControlPanel();
                Thread.Sleep(500);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("sound: ASIO settings: " + ex.Message);
            }
        }) { IsBackground = true, Name = "ASIO settings" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public void Init(IWaveProvider waveProvider) { }
    public void Play() { }
    public void Pause() { }
    public void Stop() => stop.Set();

    public void Dispose()
    {
        stop.Set();
        thread?.Join(2000);
    }
}

/// <summary>The sound devices of each driver, for the settings (id, name).</summary>
public static class AudioDevices
{
    public static List<(string Id, string Name)> For(string driver)
    {
        List<(string, string)> list = new();
        try
        {
            switch (driver)
            {
                case "asio":
                    foreach (string name in AsioOut.GetDriverNames()) list.Add((name, name));
                    break;
                case "directsound":
                    foreach (DirectSoundDeviceInfo d in DirectSoundOut.Devices)
                        if (d.Guid != Guid.Empty) list.Add((d.Guid.ToString(), d.Description));
                    break;
                case "waveout":
                    for (int i = 0; i < WaveOut.DeviceCount; i++)
                    {
                        string name = WaveOut.GetCapabilities(i).ProductName;
                        list.Add((name, name));
                    }
                    break;
                default:   // vlc, wasapi, wasapi_exclusive: the Windows endpoints (VLC's own output uses the same ids)
                    using (MMDeviceEnumerator devices = new())
                        foreach (MMDevice d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                            list.Add((d.ID, d.FriendlyName));
                    break;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("sound: the devices of " + driver + " couldn't be listed: " + ex.Message);
        }
        return list;
    }
}
