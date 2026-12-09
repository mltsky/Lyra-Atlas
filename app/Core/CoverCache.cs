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

    /// <summary>How many covers are kept in memory now (for the trace).</summary>
    public int CachedCount { get { lock (memory) return memory.Count; } }
    // the covers kept in memory: the ones used last first; past MaxInMemory the oldest go (a cell on screen keeps its own)
    private const int MaxInMemory = 260;
    private readonly LinkedList<string> memoryOrder = new();
    private readonly Dictionary<string, LinkedListNode<string>> memoryNodes = new();

    private void Touch(string key)
    {
        if (memoryNodes.TryGetValue(key, out LinkedListNode<string>? node))
        {
            memoryOrder.Remove(node);
            memoryOrder.AddFirst(node);
        }
    }

    private void Remember(string key, BitmapSource bitmap)
    {
        memory[key] = bitmap;
        if (memoryNodes.TryGetValue(key, out LinkedListNode<string>? node)) memoryOrder.Remove(node);
        memoryNodes[key] = memoryOrder.AddFirst(key);
        while (memoryOrder.Count > MaxInMemory && memoryOrder.Last is LinkedListNode<string> oldest)
        {
            memoryOrder.RemoveLast();
            memoryNodes.Remove(oldest.Value);
            memory.Remove(oldest.Value);
        }
    }
    private readonly Dictionary<string, Color> accents = new();
    private readonly HashSet<string> missing = new();                          // sem capa: não pergunta de novo nesta sessão
    private readonly Dictionary<string, List<Action<BitmapSource?>>> waiting = new();
    private readonly HashSet<string> readingDisk = new();
    private readonly LinkedList<string> queue = new();                         // mais recente na frente
    private readonly Dictionary<string, long> inFlight = new();                // url -> instante do pedido
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;   // criado na thread de UI
    private BridgeClient? client;

    private static string Directory_ => Path.Combine(AppConfig.DataDir, "Covers");
    private static string LargeDirectory => Path.Combine(AppConfig.DataDir, "CoversHQ");

    /// <summary>Size of the high-quality covers (the album page): the biggest the engines send.</summary>
    public const int LargeSize = 1200;
    private const int LargeKeep = 4;
    private readonly Dictionary<string, BitmapSource> largeMemory = new();
    private readonly LinkedList<string> largeOrder = new();                      // the most recent first (only a few are kept)
    private readonly Dictionary<string, List<Action<BitmapSource?>>> largeWaiting = new();

    public void Attach(BridgeClient bridge)
    {
        client = bridge;
    }

    public BitmapSource? TryGet(string key)
    {
        if (!memory.TryGetValue(key, out BitmapSource? hit)) return null;
        Touch(key);
        return hit;
    }

    /// <summary>Cor dominante (escurecida na hora de usar) da capa, calculada em segundo plano junto com a decodificação.</summary>
    public Color? TryGetAccent(string key) => accents.TryGetValue(key, out Color c) ? c : null;

    /// <summary>Entrega a capa pelo callback (na hora, se já estiver na memória; senão quando chegar). Sempre na thread de UI.</summary>
    public void Request(string key, Action<BitmapSource?> callback)
    {
        if (string.IsNullOrEmpty(key)) { callback(null); return; }

        if (memory.TryGetValue(key, out BitmapSource? hit)) { Touch(key); callback(hit); return; }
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
            Remember(key, bitmap);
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

    // ------------------------------------------------------------ high quality (the album page)

    /// <summary>
    /// The cover at <see cref="LargeSize"/> (memory → disk → the engine), for the album page. Null when there is none.
    /// Always on the UI thread. The thumbnail can be shown meanwhile.
    /// </summary>
    public void RequestLarge(string key, Action<BitmapSource?> callback)
    {
        if (string.IsNullOrEmpty(key) || missing.Contains(key)) { callback(null); return; }
        if (largeMemory.TryGetValue(key, out BitmapSource? hit))
        {
            largeOrder.Remove(key);
            largeOrder.AddFirst(key);
            callback(hit);
            return;
        }
        bool already = largeWaiting.TryGetValue(key, out List<Action<BitmapSource?>>? list);
        if (!already) largeWaiting[key] = list = new();
        list!.Add(callback);
        if (already) return;

        string file = LargePathFor(key);
        if (File.Exists(file))
        {
            _ = Task.Run(() =>
            {
                BitmapSource? bitmap = null;
                try { bitmap = ImageGuard.ReadFile(file, bytes => ImageTools.Decode(bytes, LargeSize), trace: false); }
                catch { bitmap = null; }
                if (bitmap == null) try { File.Delete(file); } catch { }
                Post(() =>
                {
                    if (bitmap != null) FinishLarge(key, bitmap);
                    else client?.Send(new { cmd = "get_cover", url = key, size = LargeSize });
                });
            });
            return;
        }
        if (client == null) { FinishLarge(key, null); return; }
        client.Send(new { cmd = "get_cover", url = key, size = LargeSize });
    }

    // ------------------------------------------------------------ sharp, for the album wall (Settings: high resolution)

    /// <summary>The wall's sharp covers: big enough for its largest cells, a fraction of the album page's 1200 px
    /// (each of those took 5.7 MB; a wall of them was most of the app's memory).</summary>
    public const int MediumSize = 480;
    private const int MediumKeep = 40;
    private readonly Dictionary<string, BitmapSource> mediumMemory = new();
    private readonly LinkedList<string> mediumOrder = new();

    /// <summary>The cover at <see cref="MediumSize"/>, from the album page's large file (fetched first when missing).</summary>
    public void RequestMedium(string key, Action<BitmapSource?> callback)
    {
        if (string.IsNullOrEmpty(key) || missing.Contains(key)) { callback(null); return; }
        if (mediumMemory.TryGetValue(key, out BitmapSource? hit))
        {
            mediumOrder.Remove(key);
            mediumOrder.AddFirst(key);
            callback(hit);
            return;
        }
        void FromFile()
        {
            string file = LargePathFor(key);
            _ = Task.Run(() =>
            {
                BitmapSource? bitmap = null;
                try { bitmap = ImageGuard.ReadFile(file, bytes => ImageTools.Decode(bytes, MediumSize), trace: false); }
                catch { bitmap = null; }
                Post(() =>
                {
                    if (bitmap != null)
                    {
                        mediumMemory[key] = bitmap;
                        mediumOrder.Remove(key);
                        mediumOrder.AddFirst(key);
                        while (mediumOrder.Count > MediumKeep)
                        {
                            mediumMemory.Remove(mediumOrder.Last!.Value);
                            mediumOrder.RemoveLast();
                        }
                    }
                    callback(bitmap);
                });
            });
        }
        if (File.Exists(LargePathFor(key))) FromFile();
        else RequestLarge(key, large =>
        {
            // (the large file is saved as it arrives: the wall's own size is read from it)
            if (large != null && File.Exists(LargePathFor(key))) FromFile();
            else callback(large);
        });
    }

    private void FinishLarge(string key, BitmapSource? bitmap)
    {
        if (bitmap != null)
        {
            largeMemory[key] = bitmap;
            largeOrder.Remove(key);
            largeOrder.AddFirst(key);
            while (largeOrder.Count > LargeKeep)
            {
                largeMemory.Remove(largeOrder.Last!.Value);
                largeOrder.RemoveLast();
            }
        }
        if (!largeWaiting.Remove(key, out List<Action<BitmapSource?>>? list)) return;
        foreach (Action<BitmapSource?> cb in list)
        {
            try { cb(bitmap); } catch { }
        }
    }

    private void OnLargeCover(string url, string? data)
    {
        if (!largeWaiting.ContainsKey(url)) return;
        if (string.IsNullOrEmpty(data)) { FinishLarge(url, null); return; }
        _ = Task.Run(() =>
        {
            BitmapSource? bitmap = null;
            try
            {
                byte[] bytes = Convert.FromBase64String(data);
                bitmap = ImageTools.Decode(bytes, LargeSize);
                Directory.CreateDirectory(LargeDirectory);
                File.WriteAllBytes(LargePathFor(url), bytes);
            }
            catch
            {
                bitmap = null;
            }
            Post(() => FinishLarge(url, bitmap));
        });
    }

    private static string LargePathFor(string key)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(LargeDirectory, Convert.ToHexString(hash) + ".jpg");
    }

    /// <summary>Mensagem "cover" do plugin: {url, size, data (JPEG em base64, ou null)}.</summary>
    public void OnCoverMessage(JsonElement message)
    {
        string? url = message.Str("url");
        if (url == null) return;
        if ((int)message.Num("size", ThumbSize) > ThumbSize)
        {
            OnLargeCover(url, message.Str("data"));   // a high-quality cover (the album page), not a thumbnail
            return;
        }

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

    public static string PathFor(string key)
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
            if (memoryNodes.Remove(key, out LinkedListNode<string>? gone)) memoryOrder.Remove(gone);
            accents.Remove(key);
            missing.Remove(key);
            largeMemory.Remove(key);
            largeOrder.Remove(key);
            try { File.Delete(PathFor(key)); } catch { }
            try { File.Delete(LargePathFor(key)); } catch { }
        }
    }

    /// <summary>The covers kept in memory let go (the files stay on disk: they come back from there when needed).</summary>
    public void TrimMemory()
    {
        memory.Clear();
        memoryNodes.Clear();
        memoryOrder.Clear();
        largeMemory.Clear();
        largeOrder.Clear();
        mediumMemory.Clear();
        mediumOrder.Clear();
    }

    /// <summary>Apaga o cache em disco e na memória (Configurações → Avançado).</summary>
    public void Clear()
    {
        memory.Clear();
        memoryNodes.Clear();
        memoryOrder.Clear();
        accents.Clear();
        missing.Clear();
        largeMemory.Clear();
        largeOrder.Clear();
        mediumMemory.Clear();
        mediumOrder.Clear();
        try { if (Directory.Exists(Directory_)) Directory.Delete(Directory_, true); } catch { }
        try { if (Directory.Exists(LargeDirectory)) Directory.Delete(LargeDirectory, true); } catch { }
    }
}
