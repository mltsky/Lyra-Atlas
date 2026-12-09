using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// Favoritos e notas dos ÁLBUNS, guardados só no Music Player (o MusicBee não tem nota de álbum). Ficam em
/// %AppData%\HtpcPlayer\album_marks.json, indexados pela chave do álbum (artista + título).
/// </summary>
public sealed class AlbumMarks
{
    private sealed class Mark
    {
        public bool Favorite { get; set; }
        public int Rating { get; set; }   // (antigo) 1 a 5; migrado para Half
        public int Half { get; set; }     // nota em meios pontos: 0 = sem nota própria, 1 a 10
    }

    private static string FilePath => Path.Combine(AppConfig.DataDir, "album_marks.json");

    public static AlbumMarks Current { get; } = Load();

    private readonly Dictionary<string, Mark> marks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Disparado quando algo muda (a tela refaz os rótulos).</summary>
    public event Action? Changed;

    private static AlbumMarks Load()
    {
        AlbumMarks result = new();
        try
        {
            if (File.Exists(FilePath))
            {
                Dictionary<string, Mark>? read = JsonSerializer.Deserialize<Dictionary<string, Mark>>(File.ReadAllText(FilePath));
                if (read != null)
                    foreach (KeyValuePair<string, Mark> pair in read)
                    {
                        Mark m = pair.Value;
                        if (m.Half == 0 && m.Rating > 0) m.Half = m.Rating * 2;
                        m.Rating = 0;
                        if (m.Favorite || m.Half > 0) result.marks[pair.Key] = m;
                    }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("notas dos álbuns: leitura", ex);
        }
        return result;
    }

    public bool IsFavorite(AlbumInfo album) => marks.TryGetValue(album.Key, out Mark? m) && m.Favorite;

    /// <summary>A nota que você deu ao álbum aqui (em meios pontos, 0 a 10; 0 = nenhuma).</summary>
    public int OwnHalves(AlbumInfo album) => marks.TryGetValue(album.Key, out Mark? m) ? m.Half : 0;

    /// <summary>
    /// A nota do álbum em meios pontos (0 a 10): a que você deu aqui; se não deu, a do MusicBee (a média das notas das faixas,
    /// como a "Album Rating (Calculated)" dele, com meio ponto).
    /// </summary>
    public int HalvesOf(AlbumInfo album)
    {
        int own = OwnHalves(album);
        return own > 0 ? own : ComputedHalves(album);
    }

    public static int ComputedHalves(AlbumInfo album)
    {
        double sum = 0;
        int count = 0;
        foreach (LibTrack track in album.Tracks)
        {
            if (track.Rating <= 0) continue;
            sum += track.Rating;
            count++;
        }
        return count == 0 ? 0 : Math.Clamp((int)Math.Round(sum / count * 2), 0, 10);
    }

    public void SetFavorite(AlbumInfo album, bool value)
    {
        Mark m = Get(album);
        m.Favorite = value;
        Done(album, m);
    }

    public void SetHalves(AlbumInfo album, int halves)
    {
        Mark m = Get(album);
        m.Half = Math.Clamp(halves, 0, 10);
        Done(album, m);
    }

    private Mark Get(AlbumInfo album)
    {
        if (!marks.TryGetValue(album.Key, out Mark? m)) m = new Mark();
        return m;
    }

    private void Done(AlbumInfo album, Mark m)
    {
        if (m.Favorite || m.Half > 0) marks[album.Key] = m;
        else marks.Remove(album.Key);
        Save();
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(marks));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex)
        {
            CrashLog.Write("notas dos álbuns: gravação", ex);
        }
    }

    /// <summary>"★★★½☆" para mostrar a nota (em meios pontos).</summary>
    public static string Stars(int halves)
    {
        halves = Math.Clamp(halves, 0, 10);
        int full = halves / 2, half = halves % 2;
        return new string('★', full) + (half == 1 ? "½" : "") + new string('☆', 5 - full - half);
    }

    /// <summary>"★★★½" (sem as estrelas vazias).</summary>
    public static string StarsShort(int halves)
    {
        halves = Math.Clamp(halves, 0, 10);
        return new string('★', halves / 2) + (halves % 2 == 1 ? "½" : "");
    }
}
