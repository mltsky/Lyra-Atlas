using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>Artistas favoritos, guardados só no Music Player: %AppData%\HtpcPlayer\artist_marks.json (nome do artista).</summary>
public sealed class ArtistMarks
{
    private static string FilePath => Path.Combine(AppConfig.DataDir, "artist_marks.json");

    public static ArtistMarks Current { get; } = Load();

    private readonly HashSet<string> favorites = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    private static ArtistMarks Load()
    {
        ArtistMarks result = new();
        try
        {
            if (File.Exists(FilePath))
            {
                List<string>? read = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath));
                if (read != null) foreach (string name in read) result.favorites.Add(name);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("artistas favoritos: leitura", ex);
        }
        return result;
    }

    public bool IsFavorite(string? artist) => !string.IsNullOrWhiteSpace(artist) && favorites.Contains(artist.Trim());

    public bool IsFavorite(ArtistEntry artist) => IsFavorite(artist.Name);

    public void SetFavorite(string? artist, bool value)
    {
        if (string.IsNullOrWhiteSpace(artist)) return;
        string name = artist.Trim();
        if (value ? !favorites.Add(name) : !favorites.Remove(name)) return;
        Save();
        Changed?.Invoke();
    }

    public void Toggle(string? artist) => SetFavorite(artist, !IsFavorite(artist));

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(favorites.OrderBy(x => x).ToList()));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex)
        {
            CrashLog.Write("artistas favoritos: gravação", ex);
        }
    }
}
