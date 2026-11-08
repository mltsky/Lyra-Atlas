using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>Onde fica a seleção quando a fila é atualizada por uma mudança (mover, remover, reordenar).</summary>
public static class QueueSelection
{
    /// <summary>
    /// 1) A faixa que estava selecionada continua selecionada (a que foi movida: perto do destino).
    /// 2) Se ela sumiu (foi removida): a faixa ANTERIOR; se era a primeira, a seguinte (que ocupou o lugar dela).
    /// 3) Se a fila foi trocada por outra: a faixa que está tocando.
    /// </summary>
    /// <param name="hintAbsolute">Posição (na fila toda) para onde a faixa foi enviada, se foi movida por nós.</param>
    /// <param name="playingRelative">Posição da faixa tocando dentro da nova lista.</param>
    public static int Choose(IReadOnlyList<LibTrack> before, int oldCursor, int oldOffset,
        IReadOnlyList<LibTrack> after, int newOffset, int? hintAbsolute, int playingRelative)
    {
        if (after.Count == 0) return 0;
        int playing = Math.Clamp(playingRelative, 0, after.Count - 1);
        if (oldCursor < 0 || oldCursor >= before.Count) return playing;

        string url = before[oldCursor].Url;
        int hint = (hintAbsolute ?? oldOffset + oldCursor) - newOffset;

        // 1) a mesma faixa, a mais próxima de onde estava (ou de onde foi enviada, se a fila tiver a mesma música mais de uma vez)
        int best = -1, bestDistance = int.MaxValue;
        for (int i = 0; i < after.Count; i++)
        {
            if (!string.Equals(after[i].Url, url, StringComparison.OrdinalIgnoreCase)) continue;
            int distance = Math.Abs(i - hint);
            if (distance >= bestDistance) continue;
            best = i;
            bestDistance = distance;
        }
        if (best >= 0) return best;

        // 2) ela foi removida: a anterior tem prioridade; se não há anterior, a seguinte
        if (after.Count < before.Count)
        {
            int previousAbsolute = oldOffset + oldCursor - 1;
            return previousAbsolute >= oldOffset ? Math.Clamp(previousAbsolute - newOffset, 0, after.Count - 1) : 0;
        }

        // 3) a fila foi trocada
        return playing;
    }
}
