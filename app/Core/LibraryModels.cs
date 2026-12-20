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

    // categories (Music Player's own library): modern, classical, soundtracks, with their own fields
    public string Category { get; set; } = "modern";
    public string Composer { get; set; } = "";
    public string Conductor { get; set; } = "";
    public string Work { get; set; } = "";
    public string MovementName { get; set; } = "";
    /// <summary>
    /// The custom tags read from the file (MOOD, LANGUAGE, whatever it has), by their key (x_mood…). The left panel's
    /// tabs and the sorting can use them like any other tag.
    /// </summary>
    public Dictionary<string, string>? Custom { get; set; }

    /// <summary>The file's bitrate (kbps) and sample rate (Hz), when known (Lyra's own library).</summary>
    public int Bitrate { get; set; }
    public int SampleRate { get; set; }
    public int Movement { get; set; }
    /// <summary>A big work's part the movement (number) is in: "Part One", "Erster Teil", "Act II", "Prologue" ("" = none).
    /// From the SECTION tag, the WORK tag's last part, the title, the disc's name or MusicBrainz.</summary>
    public string Section { get; set; } = "";
    public string Franchise { get; set; } = "";
    public string SoundtrackType { get; set; } = "";   // Game, Movie, TV, Anime...
    /// <summary>A soundtrack's kind: "score" (written for it) or "licensed" (songs gathered for it). Empty: not said.</summary>
    public string ScoreKind { get; set; } = "";
    public string VersionOf { get; set; } = "";     // the song this one is a version of (remix, live...), as the tag says
    public string TitleNote { get; set; } = "";   // "Remix", "Live"...: what the title said in parentheses (auto edition detection), shown small after it
    public string VersionKind { get; set; } = "";   // remix | instrumental | live | cover, as the tag says
    public string ReleaseVersion { get; set; } = "";   // which release of the album: Japanese, Deluxe, Normal...
    public string SoundtrackFor { get; set; } = "";    // the game, movie or show
    // classical works' own tags (shown on the work's page; they win over what was looked up)
    public string Opus { get; set; } = "";             // catalogue number: "Op. 67", "BWV 1007"
    public string WorkKey { get; set; } = "";          // "C minor"
    public string Composed { get; set; } = "";         // "1804–1808"
    public string Orchestra { get; set; } = "";        // orchestra or ensemble
    public string Soloists { get; set; } = "";
    public string Choir { get; set; } = "";

    /// <summary>The soundtrack's title, type or franchise were found online (the song has no such tags): shown, written only when chosen.</summary>
    public bool StGuessed { get; set; }

    /// <summary>The work and movement were read from the title (the song has no WORK tag): shown, never written by themselves.</summary>
    public bool WorkGuessed { get; set; }

    /// <summary>The title had no work in it ("Kommt, ihr Töchter…"): its album may be the work (a whole Passion).</summary>
    public bool WorkLoose { get; set; }

    /// <summary>The section was read from the work, the title or the disc's name (no SECTION tag).</summary>
    public bool SectionGuessed { get; set; }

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

    /// <summary>A classical work (its recordings are the sections, in place of discs).</summary>
    public bool IsWork { get; set; }

    /// <summary>What kind of album it is, shown with it: a work's form (Symphony, Concerto...), a soundtrack's medium (Game, Movie, Show).</summary>
    public string Group { get; set; } = "";

    /// <summary>The section (disc, or a work's recording) each song is in, when not its disc number.</summary>
    public Dictionary<string, int>? Sections { get; set; }

    public int SectionOf(LibTrack t) => Sections != null && Sections.TryGetValue(t.Url, out int s) ? s : t.DiscNo;

    /// <summary>Número de discos (o maior entre o número do disco e o total informado).</summary>
    public int DiscCount { get; set; } = 1;

    /// <summary>Nome de cada disco (quando o MusicBee tem o campo configurado).</summary>
    public Dictionary<int, string> DiscNames { get; } = new();

    public string CoverUrl => Tracks.Count > 0 ? Tracks[0].Url : "";

    /// <summary>The versions of this album bundled together (itself among them; null: it has none). Only the first is listed.</summary>
    public List<AlbumInfo>? Versions { get; set; }

    /// <summary>What tells this version from the others: its release tag, medium, format ("" = the plain one).</summary>
    public string VersionLabel { get; set; } = "";

    /// <summary>The edition shown small after the title ("Deluxe"): its Edition tag, when it has one and it is not the standard one.</summary>
    public string EditionNote
    {
        get
        {
            if (!LibraryService.AutoEditions) return "";
            string e = Tracks.Select(t => t.ReleaseVersion.Trim()).FirstOrDefault(v => v.Length > 0) ?? "";
            return e.Equals("standard", StringComparison.OrdinalIgnoreCase) || e.Equals("normal", StringComparison.OrdinalIgnoreCase) ? "" : e;
        }
    }
    public string VersionEdition { get; set; } = "";   // what makes this version (the levels of the buttons: edition › medium › format)
    public string VersionMedia { get; set; } = "";
    public string VersionFormat { get; set; } = "";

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

    /// <summary>A line about them shown under the name: a composer's years and period ("1770–1827 · Classical").</summary>
    public string Info { get; set; } = "";

    /// <summary>A composer's period id (baroque, classical, romantic...), for the period filter ("" = not known).</summary>
    public string Period { get; set; } = "";

    /// <summary>A composer's year of birth (0 = not known), to sort by.</summary>
    public int Born { get; set; }

    /// <summary>What the entry is in its category: artist, composer, performer, franchise, st_composer (names its counts and menus).</summary>
    public string Kind { get; set; } = "artist";

    private string? searchKey;
    public string SearchKey => searchKey ??= SearchText.Normalize(Name);

    /// <summary>Faixa cuja capa representa o artista enquanto não há foto dele.</summary>
    public string CoverUrl => Albums.Count > 0 ? Albums[0].CoverUrl : "";
}

public sealed record PlaylistInfo(string Url, string Name);

/// <summary>What a soundtrack is for (found online, read from its folder's soundtrack.json or typed in): the game, movie, show or anime, its kind, year, franchise, studio, description, cover and background. Edited: changed by hand (wins over the tags).</summary>
public sealed record SoundtrackTitle(string Title, string Kind, string Year, string Franchise, string Description, string Cover, string Source, string Studio,
    string Background = "", bool Edited = false, bool NoFranchise = false);   // NoFranchise: "Not part of a franchise"

/// <summary>An album a soundtrack picture goes to, and the folder its soundtrack.json is in.</summary>
public sealed record SoundtrackAlbumRef(string Album, string Folder);

/// <summary>
/// "Find the right game…": the name to search for (and the one from the album's name), the kind to look among (Game, Movie,
/// TV, Anime; "" unknown), the albums the choice goes to, and the franchise's name when it is a franchise that is looked for.
/// </summary>
public sealed record SoundtrackFindRequest(string Heading, string Name, string AlbumGuess, string Kind, IReadOnlyList<SoundtrackAlbumRef> Albums, string Franchise, Action? Back = null);

/// <summary>"Choose a cover / a background": for a title (its albums) or a franchise; Query is the name looked up; Back reopens the menu it came from.</summary>
public sealed record SoundtrackPictureRequest(string Heading, string Query, string Kind, IReadOnlyList<SoundtrackAlbumRef> Albums, string Franchise, bool Wide, Action? Back = null);

/// <summary>A franchise's description, year and picture (found online).</summary>
public sealed record FranchiseDetails(string Name, string Description, string Year, string Cover, string Source, string Background = "");

/// <summary>What is known about a classical work (from MusicBrainz, Wikidata and Wikipedia, or typed in): shown on its page.</summary>
public sealed record WorkDetails(string Composed, string Catalog, string Key, string Description, string Source, string Premiere)
{
    /// <summary>The first year it was composed in (0 = not known), to sort by.</summary>
    public int FirstYear => Composed.Length >= 4 && int.TryParse(Composed[..4], out int y) ? y : 0;
}
