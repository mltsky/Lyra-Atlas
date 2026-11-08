using System.IO;
using System.Windows.Media;

namespace HtpcPlayer.Core;

/// <summary>Uma faixa da biblioteca do MusicBee (só os dados que as telas usam).</summary>
public sealed class LibTrack
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Year { get; set; } = "";
    public string Genre { get; set; } = "";
    public int TrackNo { get; set; }
    public int DiscNo { get; set; }
    public int DiscTotal { get; set; }                  // "1/2" no tag de disco
    public string ReleaseType { get; set; } = "";       // Álbum, EP, Single, Coletânea... (campo "Release Type"): é o que aparece na info do álbum
    public string MediaType { get; set; } = "";         // LP, EP... (campo "MediaType"): só separa álbuns de mesmo nome e artista, não aparece
    public string DiscName { get; set; } = "";          // nome do disco (campo personalizado)
    public double Rating { get; set; }
    public bool Favorite { get; set; }
    public bool Banned { get; set; }                    // "Ban" do MusicBee
    public string Length { get; set; } = "";           // "3:45" (só na fila e nas playlists)

    /// <summary>Arquivo usado para buscar a capa do álbum (a 1ª faixa dele). Faixas do mesmo álbum dividem a mesma capa.</summary>
    public string CoverUrl { get; set; } = "";

    /// <summary>Artista do álbum, ou o artista da faixa quando não há.</summary>
    public string ArtistKey =>
        !string.IsNullOrWhiteSpace(AlbumArtist) ? AlbumArtist : (!string.IsNullOrWhiteSpace(Artist) ? Artist : "");

    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Path.GetFileNameWithoutExtension(Url) : Title;

    private string? searchKey;

    /// <summary>Texto normalizado para a busca (título, artista, álbum, gênero, ano e nome do arquivo).</summary>
    public string SearchKey => searchKey ??= SearchText.Normalize(
        string.Join(' ', Title, Artist, Album, AlbumArtist, Genre, Year, Path.GetFileNameWithoutExtension(Url)));

    /// <summary>Depois de editar as tags desta faixa.</summary>
    public void ResetSearchKey() => searchKey = null;
}

public sealed class AlbumInfo
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Year { get; set; } = "";
    public string ReleaseType { get; set; } = "";
    public List<LibTrack> Tracks { get; } = new();

    /// <summary>Número de discos (o maior entre o número do disco e o total informado).</summary>
    public int DiscCount { get; set; } = 1;

    /// <summary>Nome de cada disco (quando o MusicBee tem o campo configurado).</summary>
    public Dictionary<int, string> DiscNames { get; } = new();

    public string CoverUrl => Tracks.Count > 0 ? Tracks[0].Url : "";

    private string? searchKey;
    public string SearchKey => searchKey ??= SearchText.Normalize(string.Join(' ', Title, Artist, Year, ReleaseType));

    /// <summary>Cor dominante da capa (escurecida), usada na faixa de legenda do álbum. Preenchida quando a capa chega.</summary>
    public Color? Accent { get; set; }
}

public sealed class ArtistEntry
{
    public string Name { get; set; } = "";
    public List<AlbumInfo> Albums { get; } = new();
    public int TrackCount { get; set; }

    private string? searchKey;
    public string SearchKey => searchKey ??= SearchText.Normalize(Name);

    /// <summary>Faixa cuja capa representa o artista enquanto não há foto dele.</summary>
    public string CoverUrl => Albums.Count > 0 ? Albums[0].CoverUrl : "";
}

public sealed record PlaylistInfo(string Url, string Name);
