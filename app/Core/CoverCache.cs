using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>
/// Miniaturas de capa: memória → disco (%AppData%\HtpcPlayer\Covers) → plugin do MusicBee ("get_cover").
/// Ler o disco, decodificar a imagem e calcular a cor dominante acontecem em segundo plano; a interface só recebe o resultado.
/// Pedidos ao plugin são limitados (3 ao mesmo tempo) e os MAIS RECENTES são atendidos primeiro, porque são os que
/// estão na tela; os antigos ficam para depois e acabam no disco.
/// A chave é sempre a URL (arquivo) da faixa que representa a capa.
/// </summary>
public sealed class CoverCache
{
    public const int ThumbSize = 256;
    private const int MaxConcurrent = 3;
    private const int MaxQueued = 400;

    private readonly Dictionary<string, BitmapSource> memory = new();
    private readonly Dictionary<string, Color> accents = new();
    private readonly HashSet<string> missing = new();                          // sem capa: não pergunta de novo nesta sessão
    private readonly Dictionary<string, List<Action<BitmapSource?>>> waiting = new();
    private readonly HashSet<string> readingDisk = new();
    private readonly LinkedList<string> queue = new();                         // mais recente na frente
    private readonly Dictionary<string, long> inFlight = new();                // url -> instante do pedido
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;   // criado na thread de UI
    private BridgeClient? client;

    private static string Directory_ => Path.Combine(AppConfig.DataDir, "Covers");

    public void Attach(BridgeClient bridge)
    {
        client = bridge;
    }

    public BitmapSource? TryGet(string key) => memory.TryGetValue(key, out BitmapSource? hit) ? hit : null;

    /// <summary>Cor dominante (escurecida na hora de usar) da capa, calculada em segundo plano junto com a decodificação.</summary>
    public Color? TryGetAccent(string key) => accents.TryGetValue(key, out Color c) ? c : null;

    /// <summary>Entrega a capa pelo callback (na hora, se já estiver na memória; senão quando chegar). Sempre na thread de UI.</summary>
    public void Request(string key, Action<BitmapSource?> callback)
    {
        if (string.IsNullOrEmpty(key)) { callback(null); return; }

        if (memory.TryGetValue(key, out BitmapSource? hit)) { callback(hit); return; }
        if (missing.Contains(key)) { callback(null); return; }

        bool alreadyWaiting = waiting.TryGetValue(key, out List<Action<BitmapSource?>>? list);
        if (!alreadyWaiting)
        {
            list = new List<Action<BitmapSource?>>();
            waiting[key] = list;
        }
        list!.Add(callback);
        if (alreadyWaiting) return;

        // 1) disco, em segundo plano
        if (File.Exists(PathFor(key)))
        {
            ReadFromDiskAsync(key);
            return;
        }

        // 2) plugin
        queue.AddFirst(key);
        while (queue.Count > MaxQueued)
        {
            string dropped = queue.Last!.Value;
            queue.RemoveLast();
            waiting.Remove(dropped);
        }
        Pump();
    }

    private void ReadFromDiskAsync(string key)
    {
        if (!readingDisk.Add(key)) return;
        _ = Task.Run(() =>
        {
            BitmapSource? bitmap = null;
            Color? accent = null;
            try
            {
                bitmap = ImageGuard.ReadFile(PathFor(key), bytes => ImageTools.Decode(bytes, ThumbSize), trace: false);
                if (bitmap != null) accent = ImageTools.Analyze(bitmap).Palette[0];
            }
            catch
            {
                bitmap = null;
            }
            Post(() => Finish(key, bitmap, accent, fromDisk: true));
        });
    }

    private void Post(Action action)
    {
        ui.BeginInvoke(action);
    }

    /// <summary>Chega na thread de UI com a imagem pronta (ou null).</summary>
    private void Finish(string key, BitmapSource? bitmap, Color? accent, bool fromDisk)
    {
        readingDisk.Remove(key);

        if (bitmap == null && fromDisk)
        {
            // Arquivo do cache corrompido: apaga e pede de novo ao plugin
            try { File.Delete(PathFor(key)); } catch { }
            if (waiting.ContainsKey(key) && !missing.Contains(key))
            {
                queue.AddFirst(key);
                Pump();
            }
            return;
        }

        if (bitmap != null)
        {
            memory[key] = bitmap;
            if (accent is Color a) accents[key] = a;
        }
        else
        {
            missing.Add(key);
        }

        if (waiting.TryGetValue(key, out List<Action<BitmapSource?>>? list))
        {
            waiting.Remove(key);
            foreach (Action<BitmapSource?> cb in list)
            {
                try { cb(bitmap); } catch { }
            }
        }
    }

    private void Pump()
    {
        if (client == null) return;

        // Pedidos que nunca foram respondidos (plugin ocupado, erro): libera a vaga.
        long now = Environment.TickCount64;
        foreach (string stale in inFlight.Where(kv => now - kv.Value > 15000).Select(kv => kv.Key).ToList())
        {
            inFlight.Remove(stale);
            Finish(stale, null, null, fromDisk: false);
        }

        while (inFlight.Count < MaxConcurrent && queue.Count > 0)
        {
            string key = queue.First!.Value;
            queue.RemoveFirst();
            if (!waiting.ContainsKey(key)) continue;

            inFlight[key] = now;
            client.Send(new { cmd = "get_cover", url = key, size = ThumbSize });
        }
    }

    /// <summary>Mensagem "cover" do plugin: {url, size, data (JPEG em base64, ou null)}.</summary>
    public void OnCoverMessage(JsonElement message)
    {
        string? url = message.Str("url");
        if (url == null) return;

        inFlight.Remove(url);
        string? data = message.Str("data");

        if (string.IsNullOrEmpty(data))
        {
            Finish(url, null, null, fromDisk: false);
            Pump();
            return;
        }

        // Decodifica e calcula a cor fora da thread de UI
        _ = Task.Run(() =>
        {
            BitmapSource? bitmap = null;
            Color? accent = null;
            try
            {
                byte[] bytes = Convert.FromBase64String(data);
                bitmap = ImageTools.Decode(bytes, ThumbSize);
                accent = ImageTools.Analyze(bitmap).Palette[0];
                SaveToDisk(url, bytes);
            }
            catch
            {
                bitmap = null;
            }
            Post(() =>
            {
                Finish(url, bitmap, accent, fromDisk: false);
                Pump();
            });
        });
    }

    // ------------------------------------------------------------ disco

    private static string PathFor(string key)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(Directory_, Convert.ToHexString(hash) + ".jpg");
    }

    private static void SaveToDisk(string key, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Directory_);
            File.WriteAllBytes(PathFor(key), bytes);
        }
        catch
        {
            // disco cheio ou sem permissão: só perde o cache
        }
    }

    /// <summary>A capa de algumas faixas mudou (editada): esquece a antiga para ser buscada de novo no MusicBee.</summary>
    public void Forget(IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            memory.Remove(key);
            accents.Remove(key);
            missing.Remove(key);
            try { File.Delete(PathFor(key)); } catch { }
        }
    }

    /// <summary>Apaga o cache em disco e na memória (Configurações → Avançado).</summary>
    public void Clear()
    {
        memory.Clear();
        accents.Clear();
        missing.Clear();
        try { if (Directory.Exists(Directory_)) Directory.Delete(Directory_, true); } catch { }
    }
}
