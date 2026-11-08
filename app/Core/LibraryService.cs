using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>
/// Carrega a biblioteca inteira do MusicBee (em páginas de 500 faixas) e a agrupa em artistas, álbuns e faixas.
/// Fica em memória enquanto o app roda; "library_changed" invalida e a próxima abertura recarrega.
/// </summary>
public sealed partial class LibraryService
{
    private const int PageSize = 500;

    private readonly List<LibTrack> tracks = new();
    private readonly Dictionary<string, LibTrack> byUrl = new(StringComparer.OrdinalIgnoreCase);
    private List<AlbumInfo> albums = new();
    private List<ArtistEntry> artists = new();
    private List<LibTrack> tracksSorted = new();
    private BridgeClient? client;
    private int total;

    public IReadOnlyList<LibTrack> Tracks => tracksSorted;
    public IReadOnlyList<AlbumInfo> Albums => albums;
    public IReadOnlyList<ArtistEntry> Artists => artists;

    /// <summary>O álbum que contém a faixa (null se a biblioteca ainda não carregou ou a faixa não está nela).</summary>
    public AlbumInfo? AlbumOf(string url)
    {
        foreach (AlbumInfo album in albums)
            foreach (LibTrack track in album.Tracks)
                if (string.Equals(track.Url, url, StringComparison.OrdinalIgnoreCase)) return album;
        return null;
    }

    public bool Loading { get; private set; }
    public bool Loaded { get; private set; }
    public int LoadedCount => tracks.Count;
    public int TotalCount => total;

    /// <summary>Disparado no andamento do carregamento e quando termina (na thread de UI).</summary>
    public event Action? Changed;

    /// <summary>Avisa as telas para redesenhar (a capa de um álbum mudou, por exemplo).</summary>
    public void NotifyChanged() => Changed?.Invoke();

    private bool requested;          // o pedido da primeira página FOI mesmo enviado (havia conexão)
    private long lastProgress;
    private System.Windows.Threading.DispatcherTimer? watchdog;

    public void EnsureLoaded(BridgeClient bridge)
    {
        if (Loaded || Loading) return;
        client = bridge;
        Loading = true;
        RestartLoad();
        Changed?.Invoke();
    }

    /// <summary>
    /// Pede a primeira página. Se ainda não há conexão com o MusicBee (o aplicativo acabou de abrir e o menu já quer a biblioteca
    /// para o fundo), o pedido NÃO é enviado: fica esperando e é refeito assim que conectar. (Antes ele se perdia e a biblioteca
    /// ficava em "carregando 0/0" para sempre.)
    /// </summary>
    private void RestartLoad()
    {
        tracks.Clear();
        total = 0;
        lastProgress = Environment.TickCount64;
        requested = client is { IsConnected: true };
        if (requested) client!.Send(new { cmd = "get_tracks", offset = 0, limit = PageSize, refresh = true });
        StartWatchdog();
    }

    /// <summary>Conectou ao MusicBee: se a biblioteca estava esperando por isso, pede agora.</summary>
    public void ConnectionEstablished()
    {
        if (!Loading || requested) return;
        RestartLoad();
        Changed?.Invoke();
    }

    /// <summary>A conexão caiu: se estava carregando, recomeça do zero quando voltar (as páginas pendentes se perderam).</summary>
    public void ConnectionLost()
    {
        requested = false;
        if (!Loading) return;
        tracks.Clear();
        total = 0;
        Changed?.Invoke();
    }

    /// <summary>Rede de segurança: carregamento esperando conexão, ou parado sem receber páginas, é refeito sozinho.</summary>
    private void StartWatchdog()
    {
        if (watchdog == null)
        {
            watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            watchdog.Tick += (_, _) =>
            {
                if (!Loading) { watchdog.Stop(); return; }
                bool online = client is { IsConnected: true };
                bool stalled = requested && Environment.TickCount64 - lastProgress > 15000;
                if ((!requested && online) || stalled)
                {
                    RestartLoad();
                    Changed?.Invoke();
                }
            };
        }
        if (!watchdog.IsEnabled) watchdog.Start();
    }

    /// <summary>A biblioteca mudou no MusicBee: a próxima abertura da tela recarrega.</summary>
    public void Invalidate()
    {
        if (Loading) return;
        Loaded = false;
    }

    public void OnTracks(JsonElement message)
    {
        if (!Loading) return;

        // O plugin devolve o "offset" da página: páginas repetidas ou atrasadas (de um pedido refeito) são ignoradas
        int offset = (int)message.Num("offset", tracks.Count);
        if (offset != tracks.Count) return;
        lastProgress = Environment.TickCount64;

        total = (int)message.Num("total");
        int received = 0;
        foreach (JsonElement t in message.Arr("tracks"))
        {
            tracks.Add(ParseTrack(t));
            received++;
        }

        if (received > 0 && tracks.Count < total)
        {
            client?.Send(new { cmd = "get_tracks", offset = tracks.Count, limit = PageSize });
            Changed?.Invoke();
            return;
        }

        Build();
        Loading = false;
        Loaded = true;
        Changed?.Invoke();
    }

    /// <summary>
    /// Depois de salvar tags no MusicBee: atualiza as faixas daqui (sem recarregar a biblioteca inteira) e refaz álbuns e artistas,
    /// já que mudar o álbum, o artista ou o ano muda como as faixas se agrupam.
    /// </summary>
    public void ApplyTagChanges(IEnumerable<string> urls, IReadOnlyDictionary<string, string> changes)
    {
        if (!Loaded) return;
        HashSet<string> wanted = new(urls, StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack track in tracks)
        {
            if (!wanted.Contains(track.Url)) continue;
            foreach (KeyValuePair<string, string> change in changes) ApplyField(track, change.Key, change.Value);
            track.ResetSearchKey();
        }
        Build();
        Changed?.Invoke();
    }

    private static void ApplyField(LibTrack track, string field, string value)
    {
        string text = value.Trim();
        switch (field)
        {
            case "title": track.Title = text; break;
            case "artist": track.Artist = text; break;
            case "album": track.Album = text; break;
            case "album_artist": track.AlbumArtist = text; break;
            case "genre": track.Genre = text; break;
            case "year": track.Year = ExtractYear(text); break;
            case "track_no": track.TrackNo = LeadingNumber(text); break;
            case "disc_no": track.DiscNo = LeadingNumber(text); break;
            case "disc_count": track.DiscTotal = LeadingNumber(text); break;
            case "release_type": track.ReleaseType = NormalizeType(text); break;
            case "media_type": track.MediaType = NormalizeType(text); break;
            case "disc_name": track.DiscName = text; break;
        }
    }

    private static int LeadingNumber(string text)
    {
        int end = 0;
        while (end < text.Length && text[end] is >= '0' and <= '9') end++;
        return end > 0 && int.TryParse(text.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// <summary>Resposta do plugin com as durações pedidas ({url: "3:45"}). Devolve quantas faixas foram atualizadas.</summary>
    public int ApplyLengths(JsonElement lengths)
    {
        if (lengths.ValueKind != JsonValueKind.Object) return 0;

        int updated = 0;
        foreach (JsonProperty property in lengths.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            if (!byUrl.TryGetValue(property.Name, out LibTrack? track)) continue;
            track.Length = property.Value.GetString() ?? "";
            updated++;
        }
        return updated;
    }

    // ================================================================ leitura

    private static readonly Regex YearPattern = new(@"(?<!\d)(\d{4})(?!\d)", RegexOptions.Compiled);

    /// <summary>"2019-03-22", "22/03/2019" ou "2019" → "2019". Sem um número de 4 dígitos plausível, vazio.</summary>
    public static string ExtractYear(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        foreach (Match m in YearPattern.Matches(raw))
        {
            int year = int.Parse(m.Value, CultureInfo.InvariantCulture);
            if (year is >= 1000 and <= 2999) return m.Value;
        }
        return "";
    }

    public static LibTrack ParseTrack(JsonElement t)
    {
        (int disc, int discTotal) = ParseDisc(t.Str("disc_no"));
        return new LibTrack
        {
            Url = t.Str("url") ?? "",
            Title = t.Str("title") ?? "",
            Artist = t.Str("artist") ?? "",
            Album = t.Str("album") ?? "",
            AlbumArtist = t.Str("album_artist") ?? "",
            Year = ExtractYear(t.Str("year")),
            Genre = t.Str("genre") ?? "",
            TrackNo = ParseNumber(t.Str("track_no")),
            DiscNo = disc,
            DiscTotal = discTotal,
            ReleaseType = NormalizeType(t.Str("release_type")),   // aparece na info do álbum
            MediaType = NormalizeType(t.Str("media_type")),       // só separa álbuns de mesmo nome e artista
            DiscName = (t.Str("disc_name") ?? "").Trim(),
            Rating = double.TryParse(t.Str("rating"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : 0,
            Favorite = t.Bool("favorite"),
            Banned = t.Bool("banned"),
            Length = t.Str("length") ?? "",
        };
    }

    /// <summary>"3", "3/12" ou vazio.</summary>
    private static int ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int slash = text.IndexOf('/');
        string head = slash >= 0 ? text[..slash] : text;
        return int.TryParse(head.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    /// <summary>"1/2" → (1, 2).</summary>
    private static (int Disc, int Total) ParseDisc(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (0, 0);
        int slash = text.IndexOf('/');
        if (slash < 0) return (ParseNumber(text), 0);
        return (ParseNumber(text[..slash]), ParseNumber(text[(slash + 1)..]));
    }

    /// <summary>"album;compilation" → "album / compilation" (e várias separações iguais viram uma).</summary>
    private static string NormalizeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        IEnumerable<string> parts = raw.Split(new[] { ';', ',', '/', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(" / ", parts);
    }

    // ================================================================ agrupamento

    private void Build()
    {
        sortCache.Clear();
        byUrl.Clear();
        foreach (LibTrack t in tracks) byUrl[t.Url] = t;
        StringComparer comparer = StringComparer.CurrentCultureIgnoreCase;

        // 1) Álbuns: (artista do álbum, título). Se o MESMO título/artista aparece com tipos de lançamento diferentes
        //    (ex.: o "Album" e a "Compilation" com o mesmo nome), cada tipo vira um álbum separado.
        Dictionary<string, List<LibTrack>> byAlbum = new(StringComparer.OrdinalIgnoreCase);
        foreach (LibTrack t in tracks)
        {
            string key = t.ArtistKey + "\u0001" + t.Album;
            if (!byAlbum.TryGetValue(key, out List<LibTrack>? list))
            {
                list = new List<LibTrack>();
                byAlbum[key] = list;
            }
            list.Add(t);
        }

        List<AlbumInfo> built = new();
        foreach ((string key, List<LibTrack> list) in byAlbum)
        {
            // Mesmo título e artista com "MediaType" diferente (ex.: o LP e o EP): cada um vira um álbum
            int distinctTypes = list.Select(t => t.MediaType).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (distinctTypes >= 2)
            {
                foreach (IGrouping<string, LibTrack> group in list.GroupBy(t => t.MediaType, StringComparer.OrdinalIgnoreCase))
                    built.Add(MakeAlbum(key + "\u0001" + group.Key, group.ToList(), comparer));
            }
            else
            {
                built.Add(MakeAlbum(key, list, comparer));
            }
        }

        // 2) Artistas: agrupam os álbuns
        Dictionary<string, ArtistEntry> byArtist = new(StringComparer.OrdinalIgnoreCase);
        foreach (AlbumInfo album in built)
        {
            if (!byArtist.TryGetValue(album.Artist, out ArtistEntry? artist))
            {
                artist = new ArtistEntry { Name = album.Artist };
                byArtist[album.Artist] = artist;
            }
            artist.Albums.Add(album);
            artist.TrackCount += album.Tracks.Count;
        }

        foreach (ArtistEntry artist in byArtist.Values)
        {
            artist.Albums.Sort((a, b) =>
            {
                int c = string.Compare(BlankLast(a.Year), BlankLast(b.Year), StringComparison.Ordinal);
                if (c != 0) return c;
                c = comparer.Compare(a.Title, b.Title);
                return c != 0 ? c : comparer.Compare(a.ReleaseType, b.ReleaseType);
            });
        }

        artists = byArtist.Values.OrderBy(a => a.Name, comparer).ToList();
        albums = built
            .OrderBy(a => a.Artist, comparer)
            .ThenBy(a => BlankLast(a.Year), StringComparer.Ordinal)
            .ThenBy(a => a.Title, comparer)
            .ThenBy(a => a.ReleaseType, comparer)
            .ToList();
        tracksSorted = tracks.OrderBy(t => t.DisplayTitle, comparer).ToList();
    }

    private static AlbumInfo MakeAlbum(string key, List<LibTrack> list, StringComparer comparer)
    {
        LibTrack first = list[0];
        AlbumInfo album = new() { Key = key, Title = first.Album, Artist = first.ArtistKey };

        album.Tracks.AddRange(list);
        album.Tracks.Sort((a, b) =>
        {
            int c = a.DiscNo.CompareTo(b.DiscNo);
            if (c != 0) return c;
            c = a.TrackNo.CompareTo(b.TrackNo);
            return c != 0 ? c : comparer.Compare(a.DisplayTitle, b.DisplayTitle);
        });

        // O ano mais antigo dentre as faixas; o tipo de lançamento mais comum
        album.Year = list.Select(t => t.Year).Where(y => y.Length > 0).OrderBy(y => y, StringComparer.Ordinal).FirstOrDefault() ?? "";
        album.ReleaseType = list.Select(t => t.ReleaseType).Where(x => x.Length > 0)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";

        // Discos: quantos existem e como se chamam
        int maxDisc = list.Max(t => Math.Max(t.DiscNo, t.DiscTotal));
        album.DiscCount = Math.Max(1, maxDisc);
        foreach (LibTrack t in list)
        {
            if (t.DiscName.Length > 0 && !album.DiscNames.ContainsKey(t.DiscNo)) album.DiscNames[t.DiscNo] = t.DiscName;
        }

        // Capa: a 1ª faixa do álbum. Em álbuns de vários discos cada disco usa a capa da SUA primeira faixa
        // (discos podem ter imagens diferentes; se forem iguais, a imagem só se repete).
        string cover = album.CoverUrl;
        Dictionary<int, string> discCover = new();
        foreach (LibTrack t in album.Tracks)
        {
            if (!discCover.ContainsKey(t.DiscNo)) discCover[t.DiscNo] = t.Url;
            t.CoverUrl = album.DiscCount > 1 ? discCover[t.DiscNo] : cover;
        }
        return album;
    }
}
