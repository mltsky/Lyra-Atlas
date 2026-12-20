using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

public sealed class ArtistData
{
    public string Name { get; init; } = "";
    public string? Bio { get; set; }
    public string BioSource { get; set; } = "";
    public BitmapSource? Thumb { get; set; }

    /// <summary>Imagem de fundo escolhida pelo usuário para a página do artista (também vai primeiro em Fanart).</summary>
    public BitmapSource? Background { get; set; }

    /// <summary>Fotos grandes (paisagem) do artista, usadas no fundo rotativo.</summary>
    public List<BitmapSource> Fanart { get; } = new();
}

/// <summary>
/// Foto, fan art e biografia do artista, buscadas na internet e guardadas em %AppData%\HtpcPlayer\Artists.
///   1) TheAudioDB (foto, até 4 fan arts e biografia em vários idiomas)
///   2) Deezer (foto) e Wikipedia (biografia) quando o primeiro não tem
/// Tudo roda fora da thread de UI. Resultado em cache por 30 dias (2 dias se nada foi encontrado).
/// </summary>
public sealed class ArtistService
{
    private static readonly HttpClient Http = CreateHttp();

    // ================================================================ rede: ritmo, recuo e erros que NÃO são "não achou"

    private static readonly object GateLock = new();
    private static readonly Dictionary<string, long> NextAllowed = new();
    private static readonly Dictionary<string, long> PausedUntil = new();
    private static long failureCount;

    private static long Failures => Interlocked.Read(ref failureCount);
    private static void NoteFailure() => Interlocked.Increment(ref failureCount);

    private static string HostOf(string url)
    {
        try { return new Uri(url).Host.ToLowerInvariant(); }
        catch { return ""; }
    }

    /// <summary>Intervalo mínimo entre pedidos ao mesmo serviço (o TheAudioDB gratuito aceita ~30 por minuto; o Deezer ~50 a cada 5 s).</summary>
    private static int IntervalFor(string host) => host.Contains("theaudiodb") ? 2200 : host.Contains("deezer") ? 250 : 120;

    /// <summary>Espera a vez deste serviço. Devolve false se ele pediu para esperar (recuo): nem tenta, para não insistir.</summary>
    private static async Task<bool> WaitTurnAsync(string host)
    {
        long wait;
        lock (GateLock)
        {
            long now = Environment.TickCount64;
            if (PausedUntil.TryGetValue(host, out long until) && until > now) return false;

            long start = Math.Max(now, NextAllowed.TryGetValue(host, out long next) ? next : 0);
            NextAllowed[host] = start + IntervalFor(host);
            wait = start - now;
        }

        if (wait > 0) await Task.Delay((int)Math.Min(wait, 20_000)).ConfigureAwait(false);
        return true;
    }

    private static void PauseHost(string host, double seconds)
    {
        lock (GateLock) PausedUntil[host] = Environment.TickCount64 + (long)(seconds * 1000);
        CrashLog.Mark($"rede: {host} pediu para esperar ({seconds:0} s)");
    }

    /// <summary>404/400 = "não existe" (resposta legítima). Qualquer outra coisa é um problema do pedido, não do artista.</summary>
    private static void HandleBadStatus(string host, HttpResponseMessage response)
    {
        int code = (int)response.StatusCode;
        if (code is 404 or 400) return;

        NoteFailure();
        if (code is 429 or 403) PauseHost(host, Math.Clamp(response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 60, 30, 600));
        else if (code >= 500) PauseHost(host, 30);
    }
    private readonly Dictionary<string, Task<ArtistData?>> tasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> order = new();

    public static string CacheRoot => Path.Combine(AppConfig.DataDir, "Artists");

    /// <summary>
    /// Pede ao MusicBee a foto de artista que ele já tem (devolve os bytes da imagem, ou null). É o último recurso:
    /// vale quando nada foi escolhido pelo usuário nem encontrado na internet.
    /// </summary>
    public Func<string, Task<byte[]?>>? MusicBeeFallback { get; set; }

    private readonly Dictionary<string, Task<BitmapSource?>> thumbTasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> thumbAsked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> thumbRetryAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim thumbGate = new(2);   // no máximo 2 buscas de foto de lista ao mesmo tempo

    public static Task<byte[]?> DownloadAsync(string url) => TryGetBytesAsync(url);

    /// <summary>
    /// Confere (e normaliza) uma imagem baixada ANTES de guardá-la: devolve um PNG limpo de no máximo 1280 px, ou null se o arquivo está
    /// corrompido, truncado ou não é uma imagem (uma página de erro, por exemplo). Assim uma foto ruim nunca chega ao cache.
    /// </summary>
    private static byte[]? CleanDownload(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 500) return null;
        try
        {
            return SafeDecoder.ToCleanPng(bytes, 1280);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("imagem baixada descartada (inválida): " + ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Uma foto do cache que não abre é apagada (e o registro do artista também), para ser baixada de novo na próxima vez.</summary>
    private static void DiscardCorrupt(string path)
    {
        try
        {
            CrashLog.Mark("imagem corrompida removida do cache: " + path);
            File.Delete(path);
            string? folder = Path.GetDirectoryName(path);
            if (folder != null) File.Delete(Path.Combine(folder, "info.json"));
        }
        catch
        {
            // arquivo em uso: fica para a próxima
        }
    }

    private static HttpClient CreateHttp()
    {
        HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HtpcPlayer/1.0 (personal media player)");
        return http;
    }

    /// <summary>Devolve null se não achou nada (ou sem internet). Chamadas repetidas reaproveitam o mesmo resultado.</summary>
    /// <summary>How many artists' pictures are kept in memory (for the trace).</summary>
    public int CachedCount { get { lock (tasks) return tasks.Count; } }

    public Task<ArtistData?> GetAsync(string artist, string language, string apiKey)
    {
        string name = artist.Trim();
        if (name.Length == 0) return Task.FromResult<ArtistData?>(null);

        string lang = LangCode(language);
        string key = name + "|" + lang;

        lock (tasks)
        {
            if (tasks.TryGetValue(key, out Task<ArtistData?>? existing)) return existing;

            Task<ArtistData?> task = Task.Run(() => LoadAsync(name, lang, apiKey));
            tasks[key] = task;
            order.Enqueue(key);

            // Mantém só os últimos artistas em memória (as imagens decodificadas ocupam espaço).
            while (order.Count > 2)   // (the one playing and the one before: each holds its photo and up to 5 wide pictures)
            {
                string old = order.Dequeue();
                tasks.Remove(old);
            }

            // Falhou (offline?): permite tentar de novo mais tarde.
            _ = task.ContinueWith(t =>
            {
                if (t.IsFaulted || t.Result == null)
                    lock (tasks) { tasks.Remove(key); }
            });
            return task;
        }
    }

    // ================================================================ imagens banidas (não aparecem no fundo rotativo)

    private static string BanFile => Path.Combine(AppConfig.DataDir, "artist_banned_images.json");
    private static Dictionary<string, HashSet<string>>? banned;
    private static readonly object BanLock = new();

    private static Dictionary<string, HashSet<string>> Bans()
    {
        lock (BanLock)
        {
            if (banned != null) return banned;
            banned = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(BanFile))
                {
                    Dictionary<string, List<string>>? read = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(BanFile));
                    if (read != null) foreach (KeyValuePair<string, List<string>> pair in read) banned[pair.Key] = new HashSet<string>(pair.Value);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Write("imagens banidas: leitura", ex);
            }
            return banned;
        }
    }

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA1.HashData(bytes));

    /// <summary>A imagem foi banida para este artista (pelo conteúdo, ou pelo nome da origem, como "fan art 2").</summary>
    public static bool IsBanned(string artist, string label, byte[]? bytes)
    {
        Dictionary<string, HashSet<string>> all = Bans();
        lock (BanLock)
        {
            if (!all.TryGetValue(artist.Trim(), out HashSet<string>? set)) return false;
            return set.Contains("l:" + label) || (bytes != null && set.Contains("h:" + HashOf(bytes)));
        }
    }

    public void SetBanned(string artist, string label, byte[] bytes, bool value)
    {
        Dictionary<string, HashSet<string>> all = Bans();
        lock (BanLock)
        {
            string name = artist.Trim();
            if (!all.TryGetValue(name, out HashSet<string>? set)) all[name] = set = new HashSet<string>();
            string hash = "h:" + HashOf(bytes), tag = "l:" + label;
            if (value) { set.Add(hash); set.Add(tag); }
            else { set.Remove(hash); set.Remove(tag); }
            if (set.Count == 0) all.Remove(name);
            try
            {
                Directory.CreateDirectory(AppConfig.DataDir);
                File.WriteAllText(BanFile, JsonSerializer.Serialize(all.ToDictionary(p => p.Key, p => p.Value.ToList())));
            }
            catch (Exception ex)
            {
                CrashLog.Write("imagens banidas: gravação", ex);
            }
        }
        Invalidate(name: artist);
    }

    /// <summary>Esquece o artista da memória: a próxima leitura refaz a lista de imagens (sem as banidas).</summary>
    public void Invalidate(string name)
    {
        string prefix = name.Trim() + "|";
        lock (tasks)
        {
            foreach (string key in tasks.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()) tasks.Remove(key);
        }
    }

    public void ClearCache()
    {
        lock (tasks) { tasks.Clear(); order.Clear(); }
        lock (thumbTasks) { thumbTasks.Clear(); thumbAsked.Clear(); }
        try { if (Directory.Exists(CacheRoot)) Directory.Delete(CacheRoot, true); } catch { }
    }

    // ================================================================ foto leve (listas) e foto do MusicBee

    /// <summary>The list photos' width: the desktop's left panel shows them at 38 px, the TV's artist tiles at up to ~200
    /// (decoded at 300 px, the hundreds kept held ~100 MB, and about twice that once drawn).</summary>
    private const int ThumbWidth = 220;

    /// <summary>The list photos kept in memory let go (memory over its limit): they come back from disk when shown.</summary>
    public void TrimThumbs()
    {
        lock (thumbTasks) thumbTasks.Clear();
    }

    /// <summary>Every artist's pictures let go (nothing on screen): loaded again from disk when next shown.</summary>
    public void TrimAll()
    {
        lock (tasks) { tasks.Clear(); order.Clear(); }
    }


    /// <summary>A foto do disco na ordem: escolhida pelo usuário, baixada, do MusicBee.</summary>
    /// <summary>
    /// A picture from the artist's folder at the width it's shown at, through a small JPEG copy made the first time (in the
    /// folder's "small" folder). The photos and fan art saved are PNGs of 700–1280 px and ~1–2 MB under a .jpg name: each
    /// was read and decoded whole every time a list or the backdrop showed it. The copy is made again when the picture is
    /// newer; a missing picture is never read from its copy.
    /// </summary>
    private static readonly SemaphoreSlim fullDecodes = new(3);

    private static BitmapSource? ReadSized(string path, int width)
    {
        string small = Path.Combine(Path.GetDirectoryName(path)!, "small", Path.GetFileNameWithoutExtension(path) + "-" + width + ".jpg");
        try
        {
            if (File.Exists(small) && File.GetLastWriteTimeUtc(small) >= File.GetLastWriteTimeUtc(path))
                return ImageTools.DecodeUntrusted(File.ReadAllBytes(small), width);
        }
        catch { /* made again below */ }
        // (a PNG is decoded whole before it's made smaller — 4 MB for a 1000 px photo: a list asking for 100 at once
        // made the app hold ~500 MB outside .NET for good. Three at a time.)
        BitmapSource? image;
        fullDecodes.Wait();
        try { image = ImageGuard.ReadFile(path, bytes => ImageTools.DecodeUntrusted(bytes, width), trace: true); }
        finally { fullDecodes.Release(); }
        if (image == null) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(small)!);
            System.Windows.Media.Imaging.JpegBitmapEncoder jpeg = new() { QualityLevel = 88 };
            jpeg.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using FileStream output = File.Create(small);
            jpeg.Save(output);
        }
        catch { /* no copy: the picture itself next time */ }
        return image;
    }

    private static BitmapSource? ReadThumbFromDisk(string folder, int width)
    {
        foreach (string file in new[] { "custom.jpg", "thumb.jpg", "musicbee.jpg" })
        {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path)) continue;
            try
            {
                BitmapSource? image = ReadSized(path, width);
                if (image != null) return image;
            }
            catch
            {
                DiscardCorrupt(path);   // arquivo ruim: apaga (será baixado de novo) e tenta o próximo
            }
        }
        return null;
    }

    /// <summary>
    /// Só a foto do artista, de forma LEVE (para as listas de artistas): lê do disco; se ainda não existe, baixa apenas a foto
    /// (sem biografia nem fan arts), com no máximo 2 buscas ao mesmo tempo e ignorando artistas que já saíram da tela.
    /// Se a internet não tem, usa a foto do MusicBee. Devolve null se não há nenhuma.
    /// </summary>
    public Task<BitmapSource?> GetThumbAsync(string artist, string language, string apiKey)
    {
        string name = artist.Trim();
        if (name.Length == 0) return Task.FromResult<BitmapSource?>(null);

        lock (thumbTasks)
        {
            thumbAsked[name] = Environment.TickCount64;
            if (thumbRetryAt.TryGetValue(name, out long retryAt) && Environment.TickCount64 < retryAt) return Task.FromResult<BitmapSource?>(null);
            if (thumbTasks.TryGetValue(name, out Task<BitmapSource?>? existing)) return existing;

            Task<BitmapSource?> task = Task.Run(() => LoadThumbAsync(name, LangCode(language), apiKey));
            thumbTasks[name] = task;

            // Sem foto (ou o pedido falhou): não fica "lembrado" a sessão inteira. Pode tentar de novo em 1 minuto.
            _ = task.ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully || t.Result != null) return;
                lock (thumbTasks)
                {
                    thumbTasks.Remove(name);
                    thumbRetryAt[name] = Environment.TickCount64 + 60_000;
                }
            }, TaskScheduler.Default);
            if (thumbTasks.Count > 250) thumbTasks.Clear();   // limite simples de memória (as fotos voltam do disco)
            return task;
        }
    }

    private async Task<BitmapSource?> LoadThumbAsync(string name, string lang, string apiKey)
    {
        try
        {
            string folder = FolderFor(name);
            BitmapSource? onDisk = ReadThumbFromDisk(folder, ThumbWidth);
            if (onDisk != null) return onDisk;

            await thumbGate.WaitAsync().ConfigureAwait(false);
            try
            {
                // O artista já saiu da tela enquanto esperava na fila? Não busca (não perde banda com o que ninguém vê).
                bool stillWanted;
                lock (thumbTasks) stillWanted = thumbAsked.TryGetValue(name, out long asked) && Environment.TickCount64 - asked < 4000;
                if (!stillWanted)
                {
                    lock (thumbTasks) thumbTasks.Remove(name);   // pode ser pedido de novo quando voltar à tela
                    return null;
                }

                string infoPath = Path.Combine(folder, "info.json");
                CacheInfo? info = ReadInfo(infoPath);
                bool knownMissing = info != null && !info.Found && DateTime.UtcNow - info.FetchedUtc < (info.Incomplete ? TimeSpan.FromMinutes(10) : TimeSpan.FromDays(2));
                if (!knownMissing) await FetchThumbOnlyAsync(name, lang, apiKey, folder, infoPath).ConfigureAwait(false);

                await EnsureMusicBeeThumbAsync(name, folder).ConfigureAwait(false);
                return ReadThumbFromDisk(folder, ThumbWidth);
            }
            finally
            {
                thumbGate.Release();
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Baixa só a foto (TheAudioDB, depois Deezer) e a guarda como thumb.jpg.</summary>
    private async Task FetchThumbOnlyAsync(string name, string lang, string apiKey, string folder, string infoPath)
    {
        long failuresBefore = Failures;
        string? thumbUrl = null;

        List<string> keys = new();
        if (!string.IsNullOrWhiteSpace(apiKey)) keys.Add(apiKey.Trim());
        keys.Add("123");
        keys.Add("2");
        foreach (string key in keys)
        {
            using JsonDocument? doc = await TryGetJsonAsync(
                $"https://www.theaudiodb.com/api/v1/json/{key}/search.php?s={Uri.EscapeDataString(name)}").ConfigureAwait(false);
            if (doc == null) continue;
            if (doc.RootElement.TryGetProperty("artists", out JsonElement list)
                && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
                thumbUrl = Pick(list[0], "strArtistThumb");
            break;
        }

        if (thumbUrl == null)
        {
            using JsonDocument? doc = await TryGetJsonAsync(
                $"https://api.deezer.com/search/artist?q={Uri.EscapeDataString(name)}&limit=1").ConfigureAwait(false);
            if (doc != null && doc.RootElement.TryGetProperty("data", out JsonElement data)
                && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
                thumbUrl = Pick(data[0], "picture_xl") ?? Pick(data[0], "picture_big");
        }

        Directory.CreateDirectory(folder);
        bool saved = false;
        if (thumbUrl != null)
        {
            byte[]? bytes = CleanDownload(await TryGetBytesAsync(thumbUrl).ConfigureAwait(false));
            if (bytes != null)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, "thumb.jpg"), bytes).ConfigureAwait(false);
                saved = true;
            }
        }

        // Já existe um registro completo (com biografia/fan arts)? Não o sobrescreve.
        CacheInfo? existing = ReadInfo(infoPath);
        if (existing is { Partial: false } && existing.Found)
        {
            if (saved) existing.HasThumb = true;
            try { await File.WriteAllTextAsync(infoPath, JsonSerializer.Serialize(existing)).ConfigureAwait(false); } catch { }
            return;
        }

        CacheInfo info = new()
        {
            Name = name, Language = lang, FetchedUtc = DateTime.UtcNow,
            Found = saved, HasThumb = saved, Partial = true,
            Incomplete = !saved && Failures != failuresBefore,   // falhou por problema de rede: não vale "sem foto" por 2 dias
        };
        try { await File.WriteAllTextAsync(infoPath, JsonSerializer.Serialize(info)).ConfigureAwait(false); } catch { }
    }

    /// <summary>Se não há foto escolhida nem baixada, pede a do MusicBee (uma vez; a resposta fica em musicbee.jpg).</summary>
    private async Task EnsureMusicBeeThumbAsync(string name, string folder)
    {
        if (MusicBeeFallback == null) return;
        if (File.Exists(Path.Combine(folder, "custom.jpg")) || File.Exists(Path.Combine(folder, "thumb.jpg"))
            || File.Exists(Path.Combine(folder, "musicbee.jpg"))) return;

        string none = Path.Combine(folder, "musicbee.none");
        try
        {
            if (File.Exists(none) && DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < TimeSpan.FromDays(2)) return;

            byte[]? bytes = CleanDownload(await MusicBeeFallback(name).ConfigureAwait(false));
            Directory.CreateDirectory(folder);
            if (bytes != null && bytes.Length > 1000)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, "musicbee.jpg"), bytes).ConfigureAwait(false);
                try { File.Delete(none); } catch { }
            }
            else
            {
                await File.WriteAllTextAsync(none, "").ConfigureAwait(false);   // não pergunta de novo por 2 dias
            }
        }
        catch
        {
            // MusicBee desconectado ou sem a função: tenta de novo na próxima
        }
    }

    // ================================================================ foto escolhida pelo usuário

    public sealed record PictureCandidate(string Label, byte[] Bytes);

    internal static string FolderFor(string name) => Path.Combine(CacheRoot, Sha1(name.Trim().ToLowerInvariant()));

    /// <summary>The picture already saved for the artist, read from disk (null: nothing saved yet, nothing downloaded).</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Saved(string name, bool wide = false)
    {
        try
        {
            if (PictureFile(name, wide) is not { } file) return null;
            return ImageGuard.ReadFile(file, bytes => ImageTools.DecodeUntrusted(bytes, wide ? 1280 : 700), trace: true);
        }
        catch
        {
            return null;   // (being written, or not a picture after all)
        }
    }

    /// <summary>
    /// The picture already saved for the artist (wide: its background), as a file path, without downloading anything.
    /// The chosen one first, then the downloaded ones. Null: nothing saved for them yet.
    /// </summary>
    public static string? PictureFile(string name, bool wide = false)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string folder = FolderFor(name);
        // whatever this artist already has here, in the order the other modes prefer (a background as a last resort for a
        // photo, and the other way round: better their own picture than an album cover)
        string[] files = wide
            ? new[] { "custom_bg.jpg", "fanart1.jpg", "fanart2.jpg", "fanart3.jpg", "fanart4.jpg", "custom.jpg", "thumb.jpg", "musicbee.jpg" }
            : new[] { "custom.jpg", "thumb.jpg", "musicbee.jpg", "custom_bg.jpg", "fanart1.jpg", "fanart2.jpg" };
        foreach (string file in files)
        {
            string path = Path.Combine(folder, file);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>Guarda a foto escolhida (fica em %AppData%\HtpcPlayer\Artists\...\custom.jpg e passa a valer no lugar da baixada).</summary>
    /// <summary>
    /// Grava com segurança: escreve num arquivo temporário e troca pelo definitivo, tentando de novo algumas vezes (uma leitura da foto
    /// em andamento deixa o arquivo "em uso" por instantes: isso derrubava a escolha da foto com um erro).
    /// </summary>
    private static bool WriteAtomic(string path, byte[] bytes)
    {
        string temp = path + ".tmp";
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path, overwrite: true);
                return true;
            }
            catch (IOException)
            {
                Thread.Sleep(120);   // o arquivo está sendo lido agora: espera um instante
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(120);
            }
        }
        try { File.Delete(temp); } catch { }
        CrashLog.Mark("não consegui gravar (arquivo em uso): " + path);
        return false;
    }

    /// <returns>false se a imagem está corrompida ou o arquivo não pôde ser gravado.</returns>
    public bool SetCustomPicture(string name, byte[] bytes)
    {
        string folder = FolderFor(name);
        Directory.CreateDirectory(folder);
        byte[]? clean = CleanDownload(bytes);
        if (clean == null) return false;   // a imagem escolhida está corrompida: não é guardada
        if (!WriteAtomic(Path.Combine(folder, "custom.jpg"), clean)) return false;
        Forget(name);
        return true;
    }

    public void ClearCustomPicture(string name)
    {
        try { File.Delete(Path.Combine(FolderFor(name), "custom.jpg")); } catch { }
        Forget(name);
    }

    public bool HasCustomPicture(string name) => File.Exists(Path.Combine(FolderFor(name), "custom.jpg"));

    /// <summary>Guarda a imagem de FUNDO escolhida para a página do artista (custom_bg.jpg).</summary>
    public bool SetCustomBackground(string name, byte[] bytes)
    {
        string folder = FolderFor(name);
        Directory.CreateDirectory(folder);
        byte[]? clean = CleanDownload(bytes);
        if (clean == null) return false;
        if (!WriteAtomic(Path.Combine(folder, "custom_bg.jpg"), clean)) return false;
        Forget(name);
        return true;
    }

    public void ClearCustomBackground(string name)
    {
        try { File.Delete(Path.Combine(FolderFor(name), "custom_bg.jpg")); } catch { }
        Forget(name);
    }

    /// <summary>Esquece o resultado em memória deste artista para a próxima consulta ler o disco de novo.</summary>
    private void Forget(string name)
    {
        lock (thumbTasks) { thumbTasks.Remove(name.Trim()); }
        lock (tasks)
        {
            foreach (string key in tasks.Keys.Where(k => k.StartsWith(name.Trim() + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                tasks.Remove(key);
        }
    }

    /// <summary>
    /// Procura fotos do artista para o usuário escolher: foto e fan arts do TheAudioDB e as imagens que o Deezer
    /// devolve para a busca (os primeiros resultados, que podem incluir artistas de nome parecido).
    /// </summary>
    private static string GalleryDir(string artist) =>
        Path.Combine(AppConfig.DataDir, "Gallery", Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(artist.Trim().ToLowerInvariant()))));

    /// <summary>
    /// The artist's gallery: first the pictures already kept for this artist (the ones the rotating background shows, the
    /// chosen photo and background), then what the sites have for the name and for its other forms (romanized or translated),
    /// once each picture. The online part is kept for a week (it used to be kept forever, so a search that failed once left
    /// the gallery poorer than the background).
    /// </summary>
    /// <summary>The artist the biography is about: the main one ("A feat. B", "A (ft. B)", "A featuring B", "A with B" → A).
    /// Names that are one act ("Simon & Garfunkel", "Earth, Wind & Fire") stay whole.</summary>
    public static string BioName(string artist)
    {
        string s = System.Text.RegularExpressions.Regex.Replace(artist, @"\s*[\(\[]\s*(?:feat\.?|ft\.?|featuring|with)\s[^\)\]]*[\)\]]", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Split(s, @"\s+(?:feat\.?|ft\.?|featuring|with)\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0];
        return s.Trim().Length >= 1 ? s.Trim() : artist;
    }

    public async Task<List<PictureCandidate>> GetGalleryAsync(string artist, string language, string apiKey, IEnumerable<string>? alsoAs = null, bool refresh = false)
    {
        List<string> names = new() { artist.Trim() };
        foreach (string other in alsoAs ?? Enumerable.Empty<string>())
            if (!string.IsNullOrWhiteSpace(other) && !names.Contains(other.Trim(), StringComparer.OrdinalIgnoreCase)) names.Add(other.Trim());

        List<PictureCandidate> result = new();
        HashSet<string> seen = new();
        void AddUnique(PictureCandidate c)
        {
            if (seen.Add(HashOf(c.Bytes))) result.Add(c);
        }

        // 1) what is kept already (shared with the rotating background)
        foreach (string name in names)
            foreach (PictureCandidate kept in KeptPictures(name)) AddUnique(kept);

        // 2) the sites: kept for good once found (refresh: the gallery's "Look again"); an empty search is asked again after a week
        string dir = GalleryDir(artist);
        List<PictureCandidate> online = new();
        bool askedLately = false;
        try
        {
            string index = Path.Combine(dir, "index.json");
            if (refresh && Directory.Exists(dir)) Directory.Delete(dir, true);
            if (File.Exists(index))
            {
                askedLately = DateTime.UtcNow - File.GetLastWriteTimeUtc(index) < TimeSpan.FromDays(7);
                string[]? labels = JsonSerializer.Deserialize<string[]>(File.ReadAllText(index));
                for (int i = 0; labels != null && i < labels.Length; i++)
                {
                    string file = Path.Combine(dir, i + ".img");
                    if (File.Exists(file)) online.Add(new PictureCandidate(labels[i], File.ReadAllBytes(file)));
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("galeria: ler as imagens guardadas", ex);
        }

        if (online.Count == 0 && !askedLately)
        {
            foreach (string name in names)
                online.AddRange(await GetCandidatesAsync(name, language, apiKey, names).ConfigureAwait(false));
            try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                    for (int i = 0; i < online.Count; i++) File.WriteAllBytes(Path.Combine(dir, i + ".img"), online[i].Bytes);
                    File.WriteAllText(Path.Combine(dir, "index.json"), JsonSerializer.Serialize(online.Select(c => c.Label).ToArray()));
                }
                catch (Exception ex)
                {
                    CrashLog.Write("galeria: guardar as imagens", ex);
                }
        }
        foreach (PictureCandidate c in online) AddUnique(c);
        // (the same photo from two sources — Deezer's and TheAudioDB's, MusicBee's copy — once: the biggest)
        return ImagePrint.Distinct(result, c => c.Bytes);
    }

    /// <summary>The pictures kept in the artist's folder: chosen photo and background, MusicBee's, the photo, the fan arts.</summary>
    private static IEnumerable<PictureCandidate> KeptPictures(string name)
    {
        string folder = FolderFor(name);
        if (!Directory.Exists(folder)) yield break;
        List<(string File, string Label)> files = new()
        {
            ("custom_bg.jpg", "Chosen · background"), ("custom.jpg", "Chosen · photo"), ("musicbee.jpg", "MusicBee · photo"), ("thumb.jpg", "TheAudioDB · photo"),
        };
        for (int i = 1; i <= 12; i++) files.Add(($"fanart{i}.jpg", $"TheAudioDB · fan art {i}"));
        foreach ((string file, string label) in files)
        {
            string path = Path.Combine(folder, file);
            byte[]? bytes = null;
            try { if (File.Exists(path)) bytes = File.ReadAllBytes(path); }
            catch { }
            if (bytes is { Length: > 1000 }) yield return new PictureCandidate(label, bytes);
        }
    }

    public Task<List<PictureCandidate>> GetCandidatesAsync(string artist, string language, string apiKey) => GetCandidatesAsync(artist, language, apiKey, null);

    /// <param name="sameArtist">The names that are this artist (its other forms): Deezer's results with another name are left out.</param>
    public async Task<List<PictureCandidate>> GetCandidatesAsync(string artist, string language, string apiKey, IReadOnlyList<string>? sameArtist)
    {
        string name = artist.Trim();
        List<(string Label, string Url)> urls = new();

        List<string> keys = new();
        if (!string.IsNullOrWhiteSpace(apiKey)) keys.Add(apiKey.Trim());
        keys.Add("123");
        keys.Add("2");
        foreach (string key in keys)
        {
            using JsonDocument? doc = await TryGetJsonAsync(
                $"https://www.theaudiodb.com/api/v1/json/{key}/search.php?s={Uri.EscapeDataString(name)}").ConfigureAwait(false);
            if (doc == null) continue;

            if (doc.RootElement.TryGetProperty("artists", out JsonElement list)
                && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
            {
                JsonElement a = list[0];
                void Add(string label, string field)
                {
                    string? url = Pick(a, field);
                    if (url != null) urls.Add((label, url));
                }
                Add("TheAudioDB · photo", "strArtistThumb");
                Add("TheAudioDB · wide", "strArtistWideThumb");
                Add("TheAudioDB · fan art 1", "strArtistFanart");
                Add("TheAudioDB · fan art 2", "strArtistFanart2");
                Add("TheAudioDB · fan art 3", "strArtistFanart3");
                Add("TheAudioDB · fan art 4", "strArtistFanart4");
            }
            break;
        }

        using (JsonDocument? deezer = await TryGetJsonAsync(
                   $"https://api.deezer.com/search/artist?q={Uri.EscapeDataString(name)}&limit=5").ConfigureAwait(false))
        {
            if (deezer != null && deezer.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
            {
                // only the artists with this name (Deezer lists look-alikes too: "the wrong ones" in the gallery);
                // when none has it exactly, its first result, as before
                static string Plain(string? text) => new string((text ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                HashSet<string> wanted = (sameArtist ?? new[] { name }).Select(Plain).Where(x => x.Length > 0).ToHashSet();
                List<JsonElement> items = data.EnumerateArray().ToList();
                List<JsonElement> same = items.Where(i => wanted.Contains(Plain(Pick(i, "name")))).ToList();
                foreach (JsonElement item in same.Count > 0 ? same : items.Take(1))
                {
                    string? url = Pick(item, "picture_xl") ?? Pick(item, "picture_big");
                    if (url == null || url.Contains("/images/artist//")) continue;   // sem foto de verdade
                    urls.Add(("Deezer · " + (Pick(item, "name") ?? name), url));
                }
            }
        }

        Task<byte[]?>[] downloads = urls.Select(u => TryGetBytesAsync(u.Url)).ToArray();
        byte[]?[] results = await Task.WhenAll(downloads).ConfigureAwait(false);

        List<PictureCandidate> candidates = new();
        for (int i = 0; i < urls.Count; i++)
        {
            byte[]? bytes = results[i];
            if (bytes != null) candidates.Add(new PictureCandidate(urls[i].Label, bytes));
        }
        return candidates;
    }

    // ================================================================ idioma

    private static readonly HashSet<string> AudioDbLanguages = new()
    {
        "EN", "DE", "FR", "ES", "IT", "PT", "NL", "SE", "NO", "PL", "RU", "JP", "CN", "IL", "HU",
    };

    /// <summary>"pt-BR" → "PT", "ja" → "JP"... Idiomas que o TheAudioDB não tem caem para "EN".</summary>
    public static string LangCode(string language)
    {
        string two = (language ?? "en").Split('-')[0].ToLowerInvariant();
        string code = two switch { "ja" => "JP", "zh" => "CN", "he" => "IL", "sv" => "SE", "nb" or "nn" => "NO", _ => two.ToUpperInvariant() };
        return AudioDbLanguages.Contains(code) ? code : "EN";
    }

    private static string WikiLang(string code) => code switch { "JP" => "ja", "CN" => "zh", "IL" => "he", "SE" => "sv", _ => code.ToLowerInvariant() };

    // ================================================================ carga

    private sealed class CacheInfo
    {
        public string Name { get; set; } = "";
        public string Language { get; set; } = "";
        public string? Bio { get; set; }
        public string BioSource { get; set; } = "";
        public DateTime FetchedUtc { get; set; }
        public bool Found { get; set; }
        public bool HasThumb { get; set; }
        public bool Partial { get; set; }   // só a foto foi buscada (para as listas); a biografia e os fan arts ficam para quando abrir o artista
        public int FanartCount { get; set; }
        public bool Incomplete { get; set; }   // o pedido falhou no meio (limite do serviço, sem internet): tenta de novo logo, em vez de esperar dias
    }

    private static string Sha1(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)));

    private async Task<ArtistData?> LoadAsync(string name, string lang, string apiKey)
    {
        try
        {
            string folder = Path.Combine(CacheRoot, Sha1(name.ToLowerInvariant()));
            string infoPath = Path.Combine(folder, "info.json");

            CacheInfo? info = ReadInfo(infoPath);
            bool fresh = info != null
                         && info.Language == lang
                         && !info.Partial
                         && DateTime.UtcNow - info.FetchedUtc < (info.Incomplete ? TimeSpan.FromMinutes(10) : TimeSpan.FromDays(info.Found ? 30 : 2));

            if (!fresh) info = await FetchAsync(name, lang, apiKey, folder, infoPath).ConfigureAwait(false);
            // the biographies are kept with the library (library\artist-bios.json): one found is never lost — a later look-up
            // that finds nothing (offline, a site down) keeps showing it, and a backup of the library carries them
            if (info != null && !string.IsNullOrWhiteSpace(info.Bio)) StoredBios.Keep(name, lang, info.Bio!, info.BioSource);
            else if (StoredBios.Find(name, lang) is (string bio, string source))
            {
                info ??= new CacheInfo { Name = name, Language = lang, FetchedUtc = DateTime.UtcNow };
                info.Bio = bio;
                info.BioSource = source;
                info.Found = true;
            }

            await EnsureMusicBeeThumbAsync(name, folder).ConfigureAwait(false);

            bool hasCustom = File.Exists(Path.Combine(folder, "custom.jpg")) || File.Exists(Path.Combine(folder, "custom_bg.jpg"))
                             || File.Exists(Path.Combine(folder, "musicbee.jpg"));
            if (info is { Found: true } || hasCustom)
                return BuildFromDisk(name, folder, info ?? new CacheInfo { Name = name, Language = lang });
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Limpeza única depois de liberar a quarentena: os registros "não achou"/"sem foto" feitos enquanto os downloads estavam bloqueados
    /// são apagados (senão o programa os respeitaria por 2 dias), para tentar de novo.
    /// </summary>
    public static void RepairNegativeCache()
    {
        try
        {
            if (!Directory.Exists(CacheRoot)) return;
            foreach (string folder in Directory.GetDirectories(CacheRoot))
            {
                try
                {
                    string infoPath = Path.Combine(folder, "info.json");
                    bool hasPicture = File.Exists(Path.Combine(folder, "thumb.jpg")) || File.Exists(Path.Combine(folder, "custom.jpg"))
                                      || File.Exists(Path.Combine(folder, "musicbee.jpg"));
                    CacheInfo? info = ReadInfo(infoPath);
                    if (info != null && !hasPicture && (!info.Found || !info.HasThumb)) File.Delete(infoPath);
                    File.Delete(Path.Combine(folder, "musicbee.none"));
                }
                catch
                {
                    // esta pasta fica como está
                }
            }
        }
        catch
        {
            // a limpeza nunca pode causar um erro
        }
    }

    private static CacheInfo? ReadInfo(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<CacheInfo>(File.ReadAllText(path)) : null;
        }
        catch
        {
            return null;
        }
    }

    private static ArtistData BuildFromDisk(string name, string folder, CacheInfo info)
    {
        ArtistData data = new() { Name = name, Bio = info.Bio, BioSource = info.BioSource };

        try
        {
            // A foto escolhida pelo usuário tem prioridade sobre a baixada
            data.Thumb = ReadThumbFromDisk(folder, 600);
        }
        catch { }

        try
        {
            string customBackground = Path.Combine(folder, "custom_bg.jpg");
            if (File.Exists(customBackground))
            {
                BitmapSource? background = ReadSized(customBackground, 1280);
                if (background != null)
                {
                    data.Background = background;
                    data.Fanart.Add(background);
                }
            }
        }
        catch
        {
            DiscardCorrupt(Path.Combine(folder, "custom_bg.jpg"));
        }

        List<ulong> prints = data.Fanart.Select(f => ImagePrint.Of(f)).Where(p => p != null).Select(p => p!.Value).ToList();
        for (int i = 1; i <= info.FanartCount; i++)
        {
            try
            {
                string path = Path.Combine(folder, $"fanart{i}.jpg");
                if (File.Exists(path))
                {
                    if (IsBanned(name, $"TheAudioDB · fan art {i}", File.ReadAllBytes(path))) continue;   // imagem banida
                    BitmapSource? image = ReadSized(path, 1280);
                    // (the same photo twice — from two sources, or the chosen background again — shows once)
                    if (image != null && ImagePrint.Of(image) is ulong print)
                    {
                        if (prints.Any(p => ImagePrint.Same(p, print))) continue;
                        prints.Add(print);
                    }
                    if (image != null) data.Fanart.Add(image);
                }
            }
            catch
            {
                DiscardCorrupt(Path.Combine(folder, $"fanart{i}.jpg"));
            }
        }
        return data;
    }

    private async Task<CacheInfo> FetchAsync(string name, string lang, string apiKey, string folder, string infoPath)
    {
        long failuresBefore = Failures;
        string? bio = null;
        string bioSource = "";
        string? thumbUrl = null;
        List<string> fanartUrls = new();

        // 1) TheAudioDB. Tenta a chave do usuário (se houver) e as chaves públicas de teste.
        List<string> keys = new();
        if (!string.IsNullOrWhiteSpace(apiKey)) keys.Add(apiKey.Trim());
        keys.Add("123");
        keys.Add("2");

        foreach (string key in keys)
        {
            using JsonDocument? doc = await TryGetJsonAsync(
                $"https://www.theaudiodb.com/api/v1/json/{key}/search.php?s={Uri.EscapeDataString(name)}").ConfigureAwait(false);
            if (doc == null) continue; // chave recusada ou fora do ar: tenta a próxima

            if (doc.RootElement.TryGetProperty("artists", out JsonElement list)
                && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
            {
                JsonElement a = list[0];
                bio = Pick(a, "strBiography" + lang) ?? Pick(a, "strBiographyEN");
                if (bio != null) bioSource = "TheAudioDB";
                thumbUrl = Pick(a, "strArtistThumb");
                foreach (string field in new[] { "strArtistFanart", "strArtistFanart2", "strArtistFanart3", "strArtistFanart4" })
                {
                    string? url = Pick(a, field);
                    if (url != null) fanartUrls.Add(url);
                }
            }
            break; // resposta válida (achou ou não): não precisa de outras chaves
        }

        // 2) Foto pelo Deezer, se o TheAudioDB não tinha
        if (thumbUrl == null)
        {
            using JsonDocument? doc = await TryGetJsonAsync(
                $"https://api.deezer.com/search/artist?q={Uri.EscapeDataString(name)}&limit=1").ConfigureAwait(false);
            if (doc != null && doc.RootElement.TryGetProperty("data", out JsonElement data)
                && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
            {
                thumbUrl = Pick(data[0], "picture_xl") ?? Pick(data[0], "picture_big");
            }
        }

        // 3) Biografia pela Wikipedia, se o TheAudioDB não tinha
        if (string.IsNullOrWhiteSpace(bio))
        {
            foreach (string wiki in lang == "EN" ? new[] { "en" } : new[] { WikiLang(lang), "en" })
            {
                bio = await WikipediaSummaryAsync(wiki, name).ConfigureAwait(false);
                if (bio != null) { bioSource = "Wikipedia"; break; }
            }
        }

        // 4) Imagens para o disco
        Directory.CreateDirectory(folder);
        bool hasThumb = false;
        if (thumbUrl != null)
        {
            byte[]? bytes = CleanDownload(await TryGetBytesAsync(thumbUrl).ConfigureAwait(false));
            if (bytes != null) { await File.WriteAllBytesAsync(Path.Combine(folder, "thumb.jpg"), bytes).ConfigureAwait(false); hasThumb = true; }
        }

        int fanartSaved = 0;
        foreach (string url in fanartUrls)
        {
            byte[]? bytes = CleanDownload(await TryGetBytesAsync(url).ConfigureAwait(false));
            if (bytes == null) continue;
            fanartSaved++;
            await File.WriteAllBytesAsync(Path.Combine(folder, $"fanart{fanartSaved}.jpg"), bytes).ConfigureAwait(false);
        }

        CacheInfo info = new()
        {
            Name = name,
            Language = lang,
            Bio = string.IsNullOrWhiteSpace(bio) ? null : bio.Trim(),
            BioSource = bioSource,
            FetchedUtc = DateTime.UtcNow,
            Found = !string.IsNullOrWhiteSpace(bio) || hasThumb || fanartSaved > 0,
            HasThumb = hasThumb,
            FanartCount = fanartSaved,
            Incomplete = Failures != failuresBefore,   // algum pedido falhou (ex.: limite do serviço): refaz em 10 min, não em 30 dias
        };

        try { await File.WriteAllTextAsync(infoPath, JsonSerializer.Serialize(info)).ConfigureAwait(false); } catch { }
        return info;
    }

    // ================================================================ HTTP

    private static string? Pick(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out JsonElement v)) return null;
        if (v.ValueKind != JsonValueKind.String) return null;
        string? text = v.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static async Task<JsonDocument?> TryGetJsonAsync(string url)
    {
        string host = HostOf(url);
        if (!await WaitTurnAsync(host).ConfigureAwait(false))
        {
            NoteFailure();   // em recuo: conta como problema (não como "não achou")
            return null;
        }

        try
        {
            using HttpResponseMessage response = await Http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                HandleBadStatus(host, response);
                return null;
            }
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            NoteFailure();   // resposta que não é JSON (chave inválida, página de bloqueio)
            return null;
        }
        catch
        {
            NoteFailure();   // sem internet, tempo esgotado...
            PauseHost(host, 20);
            return null;
        }
    }

    private static async Task<byte[]?> TryGetBytesAsync(string url)
    {
        string host = HostOf(url);
        if (!await WaitTurnAsync(host).ConfigureAwait(false))
        {
            NoteFailure();
            return null;
        }

        try
        {
            using HttpResponseMessage response = await Http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                HandleBadStatus(host, response);
                return null;
            }
            byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            return bytes.Length is > 1000 and < 8 * 1024 * 1024 ? bytes : null;
        }
        catch
        {
            NoteFailure();
            PauseHost(host, 20);
            return null;
        }
    }

    private static async Task<string?> WikipediaSummaryAsync(string wikiLang, string name)
    {
        foreach (string title in new[] { name, name + " (musician)", name + " (band)", name + " (singer)" })
        {
            string url = $"https://{wikiLang}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title.Replace(' ', '_'))}?redirect=true";
            using JsonDocument? doc = await TryGetJsonAsync(url).ConfigureAwait(false);
            if (doc == null) continue;

            string? type = Pick(doc.RootElement, "type");
            string? extract = Pick(doc.RootElement, "extract");
            if (type == "disambiguation" || extract == null || extract.Length < 80) continue;
            return extract;
        }
        return null;
    }

    /// <summary>The artists' biographies, kept with the library (not a cache: they don't expire).</summary>
    private static class StoredBios
    {
        private sealed record Bio(string Text, string Source, DateTime When);

        private static Dictionary<string, Bio>? all;
        private static readonly object Gate = new();
        private static string FilePath => Path.Combine(Local.MusicStore.Dir, "artist-bios.json");
        private static string Key(string name, string lang) => name.Trim().ToLowerInvariant() + "|" + lang;

        private static Dictionary<string, Bio> All()
        {
            if (all != null) return all;
            try
            {
                all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, Bio>>(File.ReadAllText(FilePath)) ?? new() : new();
            }
            catch
            {
                all = new();
            }
            return all;
        }

        public static void Keep(string name, string lang, string text, string source)
        {
            lock (Gate)
            {
                Dictionary<string, Bio> map = All();
                string key = Key(name, lang);
                if (map.TryGetValue(key, out Bio? had) && had.Text == text) return;
                map[key] = new Bio(text, source, DateTime.UtcNow);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    File.WriteAllText(FilePath, JsonSerializer.Serialize(map));
                }
                catch
                {
                    // (kept in memory; saved with the next one)
                }
            }
        }

        public static (string Text, string Source)? Find(string name, string lang)
        {
            lock (Gate)
                return All().TryGetValue(Key(name, lang), out Bio? b) ? (b.Text, b.Source) : null;
        }
    }
}
