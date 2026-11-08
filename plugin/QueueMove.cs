using System;
using System.Collections.Generic;

namespace MusicBeePlugin
{
    // Reordenar a fila ("Tocando agora").
    //
    // O que o log mostrou: NowPlayingList_MoveFiles NÃO é confiável. Ele lançou ArgumentOutOfRange ao mover para o fim
    // e, em outros casos, devolveu True sem mudar nada (movimentos na faixa que toca ou antes dela). Por isso o caminho
    // principal agora usa só chamadas que já funcionam: RemoveAt + QueueFilesLast refazem o trecho da fila que vem
    // DEPOIS da faixa tocando (o que está tocando não é interrompido). MoveFiles fica como último recurso, protegido.
    public partial class Plugin
    {
        private List<string> ReadQueueUrls()
        {
            List<string> urls = new List<string>();
            for (int i = 0; i < 20000; i++)
            {
                string u = mbApiInterface.NowPlayingList_GetListFileUrl(i);
                if (string.IsNullOrEmpty(u)) break;
                urls.Add(u);
            }
            return urls;
        }

        private static bool SameList(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        /// <summary>Move a faixa de "from" para a posição FINAL "to".</summary>
        private bool MoveQueueItem(int from, int to, out string method, out string error)
        {
            method = "";
            error = null;

            List<string> original = ReadQueueUrls();
            int n = original.Count;
            int current = mbApiInterface.NowPlayingList_GetCurrentIndex();
            Log("queue_move_item " + from + " -> " + to + " (fila com " + n + " faixas; tocando a de posição " + current + ")");

            if (from < 0 || from >= n || to < 0) { error = "bad_index"; Log("  índice inválido"); return false; }
            if (to >= n) to = n - 1;
            if (from == to) { method = "noop"; return true; }
            if (from == current) { error = "cannot_move_playing_track"; Log("  a faixa que toca não pode ser movida"); return false; }

            // Ordem desejada
            List<string> expected = new List<string>(original);
            string moved = expected[from];
            expected.RemoveAt(from);
            expected.Insert(to, moved);

            // Onde a faixa tocando fica depois do movimento
            int currentAfter = from < current ? current - 1 : current;
            if (to <= currentAfter)
            {
                // Pediria para inserir ANTES (ou no lugar) da faixa tocando, o que só dá com MoveFiles.
                error = "only_after_playing_track";
                Log("  destino " + to + " fica antes/na faixa que toca (" + currentAfter + ")");
                return TryMoveFilesLastResort(from, to, expected, out method, ref error);
            }

            try
            {
                // 1) Se a faixa vem de ANTES da que toca, tira-a primeiro (a faixa tocando "anda" uma posição para trás)
                int cur = current;
                if (from < current)
                {
                    mbApiInterface.NowPlayingList_RemoveAt(from);
                    cur = current - 1;
                }

                // 2) Descobre o primeiro ponto, depois da faixa tocando, em que a fila real difere da desejada
                List<string> now = ReadQueueUrls();
                int p = cur + 1;
                while (p < now.Count && p < expected.Count && now[p] == expected[p]) p++;

                // 3) Refaz o trecho a partir daí
                for (int i = now.Count - 1; i >= p; i--) mbApiInterface.NowPlayingList_RemoveAt(i);

                string[] tail = expected.GetRange(p, expected.Count - p).ToArray();
                bool queued = tail.Length == 0 || mbApiInterface.NowPlayingList_QueueFilesLast(tail);
                Log("  refazendo a fila a partir da posição " + p + ": QueueFilesLast(" + tail.Length + ") = " + queued);

                List<string> after = ReadQueueUrls();
                if (SameList(after, expected))
                {
                    method = "refazer-trecho";
                    error = null;
                    Log("  ok");
                    return true;
                }

                Log("  conferência falhou. Esperado " + expected.Count + " faixas, a fila tem " + after.Count + ".");
                error = "rebuild_mismatch";
            }
            catch (Exception ex)
            {
                Log("  erro ao refazer a fila: " + ex);
                error = "rebuild_exception";
            }

            method = "falhou";
            return false;
        }

        private bool TryMoveFilesLastResort(int from, int to, List<string> expected, out string method, ref string error)
        {
            method = "falhou";
            try
            {
                bool result = mbApiInterface.NowPlayingList_MoveFiles(new int[] { from }, to);
                bool same = SameList(ReadQueueUrls(), expected);
                Log("  último recurso MoveFiles([" + from + "], " + to + ") = " + result + "; deu certo: " + same);
                if (same) { method = "movefiles"; error = null; return true; }
            }
            catch (Exception ex)
            {
                Log("  MoveFiles lançou: " + ex.Message);
            }
            return false;
        }
    }
}
