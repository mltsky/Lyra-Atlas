using NAudio.Dsp;
using NAudio.Wave;

namespace HtpcPlayer.Core;

/// <summary>
/// Espectro do que está tocando no computador: captura o áudio de saída do Windows (WASAPI loopback), faz a FFT e entrega
/// bandas de frequência (graves à esquerda, agudos à direita). Roda em segundo plano; a tela só lê os valores prontos.
/// É o áudio do sistema inteiro, mas como o MusicBee é quem toca, o resultado é o da música.
/// </summary>
public sealed class AudioSpectrum : IDisposable
{
    private const int FftLog2 = 11;                 // 2048 amostras
    private const int FftSize = 1 << FftLog2;
    private const int MaxBands = 256;

    private readonly object gate = new();
    private readonly float[] window = new float[FftSize];
    private readonly float[] samples = new float[FftSize];
    private readonly float[] bands = new float[MaxBands];
    private readonly Complex[] buffer = new Complex[FftSize];
    private WasapiLoopbackCapture? capture;
    private int filled;
    private int channels = 2;
    private bool is16Bit;
    private int sampleRate = 48000;
    private int bandCount = 48;
    private long lastDataTick;

    public bool Running => capture != null;

    // ---- the app's own sound output (Core/Audio): its sound is fed here directly (an exclusive output never reaches
    // Windows' mix, which the loopback capture listens to)
    private static readonly List<AudioSpectrum> live = new();
    private static long lastFeedTick;

    /// <summary>The app's own output has played lately: its sound is used, not the loopback capture's.</summary>
    private static bool Fed => Environment.TickCount64 - Interlocked.Read(ref lastFeedTick) < 500;

    /// <summary>Sound going out of the app's own output (interleaved floats).</summary>
    public static void Feed(float[] buffer, int offset, int count, int channels, int rate)
    {
        Interlocked.Exchange(ref lastFeedTick, Environment.TickCount64);
        AudioSpectrum[] now;
        lock (live) now = live.ToArray();
        foreach (AudioSpectrum s in now) s.Take(buffer, offset, count, Math.Max(1, channels), rate);
    }

    private void Take(float[] buffer, int offset, int count, int channels, int rate)
    {
        lock (feedGate)
        {
            sampleRate = rate;
            int frames = count / channels;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                for (int c = 0; c < channels; c++) sum += buffer[offset + f * channels + c];
                samples[filled++] = sum / channels;
                if (filled < FftSize) continue;
                Analyze();
                Array.Copy(samples, FftSize / 2, samples, 0, FftSize / 2);
                filled = FftSize / 2;
            }
        }
    }

    private readonly object feedGate = new();
    private int loopbackRate = 48000;

    public AudioSpectrum()
    {
        for (int i = 0; i < FftSize; i++)
            window[i] = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1))));   // janela de Hann
    }

    public bool Start(int bandsWanted)
    {
        lock (gate) bandCount = Math.Clamp(bandsWanted, 8, MaxBands);
        if (capture != null) return true;

        try
        {
            capture = new WasapiLoopbackCapture();
            channels = Math.Max(1, capture.WaveFormat.Channels);
            sampleRate = loopbackRate = capture.WaveFormat.SampleRate;
            is16Bit = capture.WaveFormat.BitsPerSample == 16;
            capture.DataAvailable += OnData;
            capture.StartRecording();
            lock (live) live.Add(this);
            return true;
        }
        catch
        {
            // sem dispositivo de áudio ou sem permissão: o visualizador simplesmente não aparece
            Stop();
            return false;
        }
    }

    public void SetBands(int count)
    {
        lock (gate) bandCount = Math.Clamp(count, 8, MaxBands);
    }

    public void Stop()
    {
        lock (live) live.Remove(this);
        WasapiLoopbackCapture? c = capture;
        capture = null;
        if (c == null) return;
        try
        {
            c.DataAvailable -= OnData;
            c.StopRecording();
            c.Dispose();
        }
        catch { }
        lock (gate) Array.Clear(bands);
    }

    /// <summary>Copia as bandas mais recentes (0–1) e diz quantas há. Zera sozinho se o áudio parou.</summary>
    public int GetBands(float[] destination)
    {
        lock (gate)
        {
            bool stale = Environment.TickCount64 - lastDataTick > 250;
            int count = Math.Min(bandCount, destination.Length);
            for (int i = 0; i < count; i++) destination[i] = stale ? 0 : bands[i];
            return count;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (Fed) return;   // (the app's own output feeds it)
        lock (feedGate) OnLoopback(e);
    }

    private void OnLoopback(WaveInEventArgs e)
    {
        sampleRate = loopbackRate;
        // Normalmente o loopback do Windows é float de 32 bits (intercalado); aceita também 16 bits
        int sampleBytes = is16Bit ? 2 : 4;
        int frameBytes = sampleBytes * channels;
        int frames = e.BytesRecorded / frameBytes;

        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                int at = f * frameBytes + c * sampleBytes;
                sum += is16Bit ? BitConverter.ToInt16(e.Buffer, at) / 32768f : BitConverter.ToSingle(e.Buffer, at);
            }
            samples[filled++] = sum / channels;

            if (filled < FftSize) continue;
            Analyze();
            // metade de sobreposição: atualiza ~2x mais rápido sem pedir mais áudio
            Array.Copy(samples, FftSize / 2, samples, 0, FftSize / 2);
            filled = FftSize / 2;
        }
    }

    private void Analyze()
    {
        for (int i = 0; i < FftSize; i++)
        {
            buffer[i].X = samples[i] * window[i];
            buffer[i].Y = 0;
        }
        FastFourierTransform.FFT(true, FftLog2, buffer);

        int count;
        lock (gate) count = bandCount;

        // Bandas em escala logarítmica entre 40 Hz e 16 kHz
        double low = 40, high = Math.Min(16000, sampleRate / 2.0 - 1);
        double binHz = (double)sampleRate / FftSize;
        float[] next = new float[count];

        for (int b = 0; b < count; b++)
        {
            double f0 = low * Math.Pow(high / low, (double)b / count);
            double f1 = low * Math.Pow(high / low, (double)(b + 1) / count);
            int i0 = Math.Clamp((int)Math.Floor(f0 / binHz), 1, FftSize / 2 - 1);
            int i1 = Math.Clamp((int)Math.Ceiling(f1 / binHz), i0 + 1, FftSize / 2);

            double peak = 0;
            for (int i = i0; i < i1; i++)
            {
                double mag = Math.Sqrt(buffer[i].X * buffer[i].X + buffer[i].Y * buffer[i].Y);
                if (mag > peak) peak = mag;
            }

            // magnitude → decibéis → 0..1 (-70 dB a -5 dB); os agudos recebem um reforço, pois têm menos energia
            double db = 20 * Math.Log10(peak + 1e-9) + 6 * Math.Log10(1 + (double)b / count * 9);
            next[b] = (float)Math.Clamp((db + 70) / 65, 0, 1);
        }

        lock (gate)
        {
            Array.Copy(next, bands, Math.Min(next.Length, bands.Length));
            lastDataTick = Environment.TickCount64;
        }
    }

    public void Dispose() => Stop();
}
