namespace HtpcPlayer.Lyrics;

public sealed class LyricsWord
{
    public double TimeMs { get; set; }
    public string Text { get; set; } = "";
}

public sealed class LyricsLine
{
    /// <summary>Início da linha em ms; -1 quando a letra não é sincronizada.</summary>
    public double TimeMs { get; set; } = -1;
    public string Text { get; set; } = "";

    /// <summary>Preenchido só em LRC "enhanced" (tempo por palavra).</summary>
    public List<LyricsWord>? Words { get; set; }
}

public sealed class LyricsDoc
{
    public List<LyricsLine> Lines { get; } = new();
    public bool IsSynced { get; set; }
    public string Source { get; set; } = "";
    public string? Title { get; set; }
    public string? Artist { get; set; }

    /// <summary>Índice da última linha cujo tempo já passou (-1 se ainda não começou).</summary>
    public int IndexAt(double positionMs)
    {
        int lo = 0, hi = Lines.Count - 1, result = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Lines[mid].TimeMs <= positionMs) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }
}
