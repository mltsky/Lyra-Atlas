using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace HtpcPlayer.Core;

/// <summary>
/// Proteção contra imagens que derrubam o decodificador nativo do Windows (WPF/WIC), o que mata o programa inteiro sem erro nenhum.
///
/// 1) Antes de decodificar, confere o CABEÇALHO (JPEG/PNG): dimensões absurdas, JPEG de 12 bits ou CMYK são recusados com uma exceção comum.
/// 2) Cada leitura de arquivo do cache deixa um "marcador" em %AppData%\HtpcPlayer\decoding enquanto dura. Se o programa morrer no meio,
///    na próxima abertura o arquivo daquele marcador vai para QUARENTENA (renomeado para .bad) e nunca mais é lido nem baixado de novo.
///    Assim uma imagem ruim custa no máximo UM fechamento, em vez de um ciclo de travamentos.
/// </summary>
public static class ImageGuard
{
    private const long MaxPixels = 36_000_000;   // ~6000 x 6000

    private static string Dir => Path.Combine(AppConfig.DataDir, "decoding");

    // ================================================================ cabeçalho

    /// <summary>Uma descrição curta da imagem (formato, tamanho, componentes), para o rastro.</summary>
    public static string Describe(byte[] b)
    {
        if (TryJpeg(b, out int w, out int h, out int components, out int precision, out bool progressive))
            return $"JPEG {w}x{h} {components} comp. {precision} bits{(progressive ? " progressivo" : "")}";
        if (TryPng(b, out w, out h, out int depth, out int colorType, out int interlace))
            return $"PNG {w}x{h} {depth} bits tipo {colorType}{(interlace != 0 ? " entrelaçado" : "")}";
        return $"formato desconhecido ({b.Length} bytes)";
    }

    /// <summary>A JPEG's or PNG's size from its header (no decoder involved). false: another format, or no size found.</summary>
    public static bool TrySize(byte[] b, out int width, out int height)
    {
        if (TryJpeg(b, out width, out height, out _, out _, out _)) return true;
        return TryPng(b, out width, out height, out _, out _, out _);
    }

    /// <summary>false se o cabeçalho mostra algo que o decodificador não aguenta com segurança.</summary>
    public static bool IsSafe(byte[] b, out string reason)
    {
        reason = "";
        if (TryJpeg(b, out int w, out int h, out int components, out int precision, out _))
        {
            if (w < 1 || h < 1) { reason = "JPEG sem tamanho"; return false; }
            if ((long)w * h > MaxPixels) { reason = $"JPEG grande demais ({w}x{h})"; return false; }
            if (precision != 8) { reason = $"JPEG de {precision} bits"; return false; }
            if (components is not (1 or 3)) { reason = $"JPEG com {components} componentes (CMYK?)"; return false; }
        }
        else if (TryPng(b, out w, out h, out _, out _, out _))
        {
            if (w < 1 || h < 1) { reason = "PNG sem tamanho"; return false; }
            if ((long)w * h > MaxPixels) { reason = $"PNG grande demais ({w}x{h})"; return false; }
        }
        return true;
    }

    private static bool TryJpeg(byte[] b, out int width, out int height, out int components, out int precision, out bool progressive)
    {
        width = height = components = precision = 0;
        progressive = false;
        if (b.Length < 12 || b[0] != 0xFF || b[1] != 0xD8) return false;

        int i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            int marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker == 0x00 || marker == 0x01 || marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; }   // sem tamanho

            int length = (b[i + 2] << 8) | b[i + 3];
            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC5 or 0xC6 or 0xC7 or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF)
            {
                precision = b[i + 4];
                height = (b[i + 5] << 8) | b[i + 6];
                width = (b[i + 7] << 8) | b[i + 8];
                components = b[i + 9];
                progressive = marker is 0xC2 or 0xC6 or 0xCA or 0xCE;
                return true;
            }
            if (marker == 0xD9 || marker == 0xDA) return false;   // fim ou início da imagem sem ter achado o tamanho
            i += 2 + Math.Max(2, length);
        }
        return false;
    }

    private static bool TryPng(byte[] b, out int width, out int height, out int depth, out int colorType, out int interlace)
    {
        width = height = depth = colorType = interlace = 0;
        if (b.Length < 33 || b[0] != 0x89 || b[1] != 0x50 || b[2] != 0x4E || b[3] != 0x47) return false;
        width = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
        height = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
        depth = b[24];
        colorType = b[25];
        interlace = b[28];
        return true;
    }

    // ================================================================ leitura protegida de arquivos do cache

    /// <summary>
    /// Lê e decodifica um arquivo de imagem do cache com marcador de quarentena. Arquivos já em quarentena (.bad) devolvem null.
    /// </summary>
    /// <param name="trace">Registra a leitura (com a descrição do cabeçalho) ANTES de decodificar: se o programa morrer, é a última linha.</param>
    public static T? DecodeFile<T>(string path, Func<byte[], T> decode, bool trace) where T : class
    {
        if (path.EndsWith(".bad", StringComparison.OrdinalIgnoreCase) || File.Exists(path + ".bad")) return null;

        byte[] bytes = File.ReadAllBytes(path);
        if (trace)
            CrashLog.Mark("imagem: " + Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path) + "  " + Describe(bytes));

        string marker = Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(path))) + ".txt");
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(marker, path);
        }
        catch
        {
            // sem marcador: segue sem a proteção de quarentena
        }

        try
        {
            return decode(bytes);
        }
        finally
        {
            try { File.Delete(marker); } catch { }
        }
    }

    /// <summary>
    /// Lê e decodifica SEM marcador nem quarentena. É o caminho das fotos de artistas (lidas por um decodificador gerenciado, que não consegue
    /// derrubar o programa) e das capas: antes, um fechamento qualquer deixava marcadores que bloqueavam, por engano, fotos boas para sempre.
    /// </summary>
    private static readonly HashSet<string> traced = new(StringComparer.OrdinalIgnoreCase);

    public static T? ReadFile<T>(string path, Func<byte[], T> decode, bool trace) where T : class
    {
        byte[] bytes = File.ReadAllBytes(path);
        // (each file in the trace once a session: the same photos were written down every time a list showed them)
        bool first;
        lock (traced) first = traced.Add(path);
        if (trace && first)
            CrashLog.Mark("imagem: " + Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path) + "  " + Describe(bytes));
        return decode(bytes);
    }

    /// <summary>
    /// Limpeza única: devolve (renomeando de volta) as imagens que o antigo sistema de quarentena bloqueou por engano e apaga os marcadores
    /// que sobraram. As travadas daquela época eram um laço infinito no fundo do artista, não imagens ruins.
    /// </summary>
    public static void ReleaseQuarantine()
    {
        try
        {
            foreach (string folder in new[] { Path.Combine(AppConfig.DataDir, "Artists"), Path.Combine(AppConfig.DataDir, "Covers") })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string bad in Directory.EnumerateFiles(folder, "*.bad", SearchOption.AllDirectories).ToList())
                {
                    try
                    {
                        string original = bad[..^4];
                        if (File.Exists(original)) File.Delete(bad);
                        else File.Move(bad, original);
                    }
                    catch
                    {
                        // arquivo em uso: fica para depois
                    }
                }
            }

            if (Directory.Exists(Dir))
            {
                foreach (string marker in Directory.GetFiles(Dir, "*.txt"))
                {
                    try { File.Delete(marker); } catch { }
                }
            }
        }
        catch
        {
            // a limpeza nunca pode causar um erro
        }
    }

    /// <summary>No começo: arquivos cujo marcador sobrou (o programa morreu lendo-os) vão para quarentena.</summary>
    public static void QuarantineLeftovers()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            foreach (string marker in Directory.GetFiles(Dir, "*.txt"))
            {
                try
                {
                    string path = File.ReadAllText(marker).Trim();
                    if (path.Length > 0 && File.Exists(path))
                    {
                        string bad = path + ".bad";
                        try { File.Delete(bad); } catch { }
                        File.Move(path, bad);
                        CrashLog.Mark("imagem em quarentena (o programa morreu ao lê-la): " + path);
                    }
                }
                catch
                {
                    // arquivo em uso ou já removido
                }
                try { File.Delete(marker); } catch { }
            }
        }
        catch
        {
            // a proteção nunca pode causar um erro
        }
    }

    /// <summary>Esta imagem já foi para a quarentena? (para não baixar/gravar de novo.)</summary>
    public static bool IsBlocked(string path) => File.Exists(path + ".bad");
}
