using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HtpcPlayer.Core;

public enum UiSound { Move, Select, Back, Tab, Toggle, Open, Close, Error, Success, Startup }

/// <summary>
/// Sons da interface (mover, selecionar, voltar...). Um "pacote de sons" é uma pasta com um arquivo por evento
/// (move.wav, select.wav, back.wav, tab.wav, toggle.wav, open.wav, close.wav, error.wav, success.wav, startup.wav; também vale mp3).
/// Há pacotes prontos gerados por síntese (não precisam de arquivos): crystal, soft, click e retro.
/// Os pacotes do usuário ficam em %AppData%\HtpcPlayer\Sounds\&lt;nome&gt; (ou na pasta Sounds ao lado do programa).
/// Todos os sons ficam na memória e saem por UM misturador, então tocam sem atraso e sem abrir um dispositivo a cada vez.
/// </summary>
public sealed class SoundService : IDisposable
{
    public static SoundService? Instance { get; private set; }

    public const string DefaultPack = "crystal";
    private const int Rate = 44100;
    private static readonly string[] BuiltIn = { "crystal", "soft", "click", "retro", "subtle" };
    private static readonly WaveFormat MixFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

    private readonly Dictionary<UiSound, float[]> sounds = new();
    private readonly Dictionary<UiSound, long> lastPlayed = new();
    private readonly object gate = new();
    private WaveOutEvent? output;
    private MixingSampleProvider? mixer;
    private bool failed;

    public bool Enabled { get; set; } = true;
    public double Volume { get; set; } = 0.35;
    public bool MoveSounds { get; set; } = true;
    public string Pack { get; private set; } = "";

    public SoundService()
    {
        Instance = this;
    }

    public static string UserDir => Path.Combine(AppConfig.DataDir, "Sounds");
    public static string BundledDir => Path.Combine(AppContext.BaseDirectory, "Sounds");

    public static IReadOnlyList<string> PackNames()
    {
        List<string> names = BuiltIn.Where(n => !AddonManager.IsHidden(AddonKind.Sound, n)).ToList();
        foreach (string root in new[] { UserDir, BundledDir })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(folder);
                if (AddonManager.IsHidden(AddonKind.Sound, name)) continue;
                if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
            }
        }
        return names;
    }

    /// <summary>Carrega um pacote (pronto ou pasta). Um nome que não existe cai no pacote padrão.</summary>
    public void LoadPack(string? name)
    {
        string wanted = string.IsNullOrWhiteSpace(name) ? DefaultPack : name.Trim();
        Dictionary<UiSound, float[]> loaded;

        try
        {
            loaded = BuiltIn.Contains(wanted, StringComparer.OrdinalIgnoreCase)
                ? Synthesize(wanted.ToLowerInvariant())
                : LoadFolder(wanted) ?? Synthesize(DefaultPack);
        }
        catch
        {
            loaded = new Dictionary<UiSound, float[]>();
        }

        lock (gate)
        {
            sounds.Clear();
            foreach (KeyValuePair<UiSound, float[]> pair in loaded) sounds[pair.Key] = pair.Value;
            Pack = wanted;
        }
    }

    public void Play(UiSound sound)
    {
        if (!Enabled || failed || Volume < 0.005) return;
        if (sound == UiSound.Move && !MoveSounds) return;

        long now = Environment.TickCount64;
        lock (gate)
        {
            if (!sounds.TryGetValue(sound, out float[]? data)) return;

            // Segurar uma tecla de direção não pode virar uma metralhadora de sons
            long minGap = sound == UiSound.Move ? 45 : 25;
            if (lastPlayed.TryGetValue(sound, out long last) && now - last < minGap) return;
            lastPlayed[sound] = now;

            if (!EnsureOutput()) return;
            mixer!.AddMixerInput(new SoundSource(data, (float)Math.Clamp(Volume, 0, 1)));
        }
    }

    private bool EnsureOutput()
    {
        if (output != null) return true;
        try
        {
            mixer = new MixingSampleProvider(MixFormat) { ReadFully = true };
            output = new WaveOutEvent { DesiredLatency = 70 };
            output.Init(mixer);
            output.Play();
            return true;
        }
        catch
        {
            failed = true;   // sem dispositivo de áudio: a interface segue sem sons
            output?.Dispose();
            output = null;
            return false;
        }
    }

    public void Dispose()
    {
        try { output?.Dispose(); } catch { }
        output = null;
    }

    // ================================================================ pacotes em pasta

    private static Dictionary<UiSound, float[]>? LoadFolder(string name)
    {
        string? folder = null;
        foreach (string root in new[] { UserDir, BundledDir })
        {
            string candidate = Path.Combine(root, name);
            if (Directory.Exists(candidate)) { folder = candidate; break; }
        }
        if (folder == null) return null;

        Dictionary<UiSound, float[]> result = new();
        foreach (UiSound sound in Enum.GetValues<UiSound>())
        {
            foreach (string extension in new[] { ".wav", ".mp3", ".flac", ".m4a", ".wma", ".aiff" })
            {
                string file = Path.Combine(folder, sound.ToString().ToLowerInvariant() + extension);
                if (!File.Exists(file)) continue;
                try
                {
                    result[sound] = ReadFile(file);
                    break;
                }
                catch
                {
                    // arquivo ilegível: este evento fica sem som
                }
            }
        }
        return result;
    }

    /// <summary>Lê um arquivo de som e o converte para o formato do misturador (estéreo, 44,1 kHz).</summary>
    private static float[] ReadFile(string path)
    {
        using AudioFileReader reader = new(path);
        ISampleProvider source = reader;
        if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
        if (source.WaveFormat.SampleRate != Rate) source = new WdlResamplingSampleProvider(source, Rate);

        List<float> samples = new();
        float[] buffer = new float[Rate * 2];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++) samples.Add(buffer[i]);
            if (samples.Count > Rate * 2 * 10) break;   // sons de interface: no máximo 10 s
        }
        return samples.ToArray();
    }

    // ================================================================ pacotes gerados por síntese

    private enum Shape { Bell, Sine, Square, Click }

    private static readonly Dictionary<UiSound, (double Freq, double StartMs, double Gain)[]> Melodies = new()
    {
        [UiSound.Move] = new[] { (1318.0, 0.0, 0.5) },
        [UiSound.Select] = new[] { (1568.0, 0.0, 0.6), (2093.0, 45.0, 0.45) },
        [UiSound.Back] = new[] { (1175.0, 0.0, 0.5), (880.0, 50.0, 0.4) },
        [UiSound.Tab] = new[] { (1480.0, 0.0, 0.45) },
        [UiSound.Toggle] = new[] { (1760.0, 0.0, 0.4), (1318.0, 40.0, 0.3) },
        [UiSound.Open] = new[] { (784.0, 0.0, 0.45), (988.0, 70.0, 0.45), (1318.0, 140.0, 0.5) },
        [UiSound.Close] = new[] { (1318.0, 0.0, 0.45), (988.0, 70.0, 0.4), (784.0, 140.0, 0.4) },
        [UiSound.Error] = new[] { (330.0, 0.0, 0.6), (311.0, 90.0, 0.6) },
        [UiSound.Success] = new[] { (1046.0, 0.0, 0.45), (1318.0, 70.0, 0.45), (1568.0, 140.0, 0.5) },
        [UiSound.Startup] = new[] { (523.0, 0.0, 0.4), (659.0, 120.0, 0.4), (784.0, 240.0, 0.4), (1046.0, 360.0, 0.5) },
    };

    // Pacote "subtle": notas graves e redondas (65–200 Hz), sem "bips", com decaimento longo e um leve "tum" de afinação
    private static readonly Dictionary<UiSound, (double Freq, double StartMs, double Gain, double DecayMs)[]> DeepMelodies = new()
    {
        [UiSound.Move] = new[] { (110.0, 0.0, 0.7, 260.0) },
        [UiSound.Select] = new[] { (82.0, 0.0, 0.8, 380.0), (123.0, 70.0, 0.6, 420.0) },
        [UiSound.Back] = new[] { (123.0, 0.0, 0.7, 340.0), (82.0, 60.0, 0.7, 420.0) },
        [UiSound.Tab] = new[] { (98.0, 0.0, 0.6, 300.0) },
        [UiSound.Toggle] = new[] { (92.0, 0.0, 0.6, 300.0), (138.0, 60.0, 0.5, 320.0) },
        [UiSound.Open] = new[] { (65.0, 0.0, 0.7, 500.0), (98.0, 110.0, 0.6, 500.0), (147.0, 220.0, 0.55, 600.0) },
        [UiSound.Close] = new[] { (147.0, 0.0, 0.6, 420.0), (98.0, 110.0, 0.6, 500.0), (65.0, 220.0, 0.7, 600.0) },
        [UiSound.Error] = new[] { (73.0, 0.0, 0.7, 520.0), (77.8, 0.0, 0.7, 520.0), (69.0, 130.0, 0.7, 620.0) },
        [UiSound.Success] = new[] { (87.0, 0.0, 0.6, 500.0), (110.0, 110.0, 0.6, 550.0), (131.0, 220.0, 0.6, 700.0) },
        [UiSound.Startup] = new[] { (55.0, 0.0, 0.7, 900.0), (82.0, 200.0, 0.6, 900.0), (110.0, 420.0, 0.55, 1000.0), (165.0, 640.0, 0.5, 1200.0) },
    };

    private static Dictionary<UiSound, float[]> SynthesizeDeep()
    {
        Dictionary<UiSound, float[]> result = new();
        foreach (KeyValuePair<UiSound, (double Freq, double StartMs, double Gain, double DecayMs)[]> melody in DeepMelodies)
        {
            double endMs = melody.Value.Max(n => n.StartMs + n.DecayMs * 3.5);
            int length = (int)(endMs / 1000.0 * Rate);
            float[] data = new float[length * 2];

            foreach ((double freq, double startMs, double noteGain, double decayMs) in melody.Value)
            {
                int offset = (int)(startMs / 1000.0 * Rate);
                int count = (int)(decayMs * 3.5 / 1000.0 * Rate);
                double tau = decayMs / 1000.0;
                const double glide = 0.22, glideTau = 0.07;
                for (int i = 0; i < count && offset + i < length; i++)
                {
                    double t = i / (double)Rate;
                    // a afinação começa um pouco acima e desce até a nota (o "tum")
                    double phase = 2 * Math.PI * freq * (t + glide * glideTau * (1 - Math.Exp(-t / glideTau)));
                    double tone = Math.Sin(phase) + 0.32 * Math.Sin(phase * 2) + 0.1 * Math.Sin(phase * 3);
                    double envelope = Math.Min(1.0, t / 0.012) * Math.Exp(-t / tau);
                    double tail = Math.Min(1.0, (count - i) / (0.04 * Rate));   // fecha o final sem estalo
                    float value = (float)(tone * envelope * tail * noteGain * 0.5);
                    data[(offset + i) * 2] += value;
                    data[(offset + i) * 2 + 1] += value;
                }
            }
            result[melody.Key] = data;
        }
        return result;
    }

    private static Dictionary<UiSound, float[]> Synthesize(string pack)
    {
        if (pack == "subtle") return SynthesizeDeep();

        // forma de onda, multiplicador de frequência, duração do decaimento (ms) e volume de cada pacote
        (Shape shape, double multiplier, double decayMs, double gain) = pack switch
        {
            "soft" => (Shape.Sine, 0.5, 170.0, 0.55),
            "click" => (Shape.Click, 1.6, 14.0, 0.7),
            "retro" => (Shape.Square, 0.7, 70.0, 0.22),
            _ => (Shape.Bell, 1.0, 190.0, 0.42),   // crystal
        };

        Dictionary<UiSound, float[]> result = new();
        foreach (KeyValuePair<UiSound, (double Freq, double StartMs, double Gain)[]> melody in Melodies)
        {
            double lastStart = melody.Value.Max(n => n.StartMs);
            int length = (int)((lastStart + decayMs * 6) / 1000.0 * Rate);
            float[] data = new float[length * 2];

            foreach ((double freq, double startMs, double noteGain) in melody.Value)
            {
                int offset = (int)(startMs / 1000.0 * Rate);
                int count = (int)(decayMs * 6 / 1000.0 * Rate);
                for (int i = 0; i < count && offset + i < length; i++)
                {
                    double t = i / (double)Rate;
                    double envelope = Math.Min(1.0, t / 0.003) * Math.Exp(-t / (decayMs / 1000.0));
                    float value = (float)(Wave(shape, freq * multiplier, t) * envelope * noteGain * gain);
                    data[(offset + i) * 2] += value;
                    data[(offset + i) * 2 + 1] += value;
                }
            }
            result[melody.Key] = data;
        }
        return result;
    }

    private static double Wave(Shape shape, double freq, double t)
    {
        double phase = 2 * Math.PI * freq * t;
        return shape switch
        {
            Shape.Square => Math.Sign(Math.Sin(phase)) * 0.6,
            Shape.Click => Math.Sin(phase) * (t < 0.004 ? 1.0 : 0.3),
            Shape.Sine => Math.Sin(phase),
            _ => Math.Sin(phase) + 0.38 * Math.Sin(phase * 2.01) + 0.14 * Math.Sin(phase * 3.02),   // sino de cristal
        };
    }

    private sealed class SoundSource : ISampleProvider
    {
        private readonly float[] data;
        private readonly float gain;
        private int position;

        public SoundSource(float[] data, float gain)
        {
            this.data = data;
            this.gain = gain;
        }

        public WaveFormat WaveFormat => MixFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            int n = Math.Min(data.Length - position, count);
            for (int i = 0; i < n; i++) buffer[offset + i] = data[position + i] * gain;
            position += n;
            return n;
        }
    }
}
