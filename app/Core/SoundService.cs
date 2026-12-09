using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HtpcPlayer.Core;

public enum UiSound { Move, Select, Back, Tab, Toggle, Open, Close, Error, Success, Startup }

/// <summary>
/// Sons da interface (mover, selecionar, voltar...). Um "pacote de sons" é uma pasta com um arquivo por evento
/// (move.wav, select.wav, back.wav, tab.wav, toggle.wav, open.wav, close.wav, error.wav, success.wav, startup.wav; também vale mp3).
/// The pack that comes with the app is "modern" (Sounds\modern next to the program; tools/make_sounds.py makes its files).
/// Os pacotes do usuário ficam em %AppData%\HtpcPlayer\Sounds\&lt;nome&gt; (ou na pasta Sounds ao lado do programa).
/// Todos os sons ficam na memória e saem por UM misturador, então tocam sem atraso e sem abrir um dispositivo a cada vez.
/// </summary>
public sealed class SoundService : IDisposable
{
    public static SoundService? Instance { get; private set; }

    public const string DefaultPack = "modern";
    private const int Rate = 44100;

    // the packs made by synthesis in older versions (crystal, soft...) are gone: their names now mean the new pack
    private static readonly string[] Retired = { "crystal", "soft", "click", "retro", "subtle" };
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
        List<string> names = new();
        foreach (string root in new[] { BundledDir, UserDir })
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

    /// <summary>The pack a name means: the default for none, and for the retired synthesized packs.</summary>
    public static string Resolve(string? name) =>
        string.IsNullOrWhiteSpace(name) || IsRetired(name) ? DefaultPack : name.Trim();

    public static bool IsRetired(string? name) => name != null && Retired.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Carrega um pacote (pronto ou pasta). Um nome que não existe cai no pacote padrão.</summary>
    public void LoadPack(string? name)
    {
        string wanted = Resolve(name);
        Dictionary<UiSound, float[]> loaded;

        try
        {
            loaded = LoadFolder(wanted) ?? LoadFolder(DefaultPack) ?? new Dictionary<UiSound, float[]>();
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
