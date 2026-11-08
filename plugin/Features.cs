using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MusicBeePlugin
{
    // Favoritos, nota (estrelas) e letras.
    public partial class Plugin
    {
        private const int MaxQuickEditFiles = 200;
        private const int MaxLyricsChars = 500000;

        // Arquivos de letra ao lado do áudio, na ordem em que são oferecidos ao app.
        private static readonly string[] SyncedSidecarExtensions = { ".lrc", ".elrc", ".srt", ".vtt" };
        private static readonly string[] PlainSidecarExtensions = { ".txt" };

        /// <summary>Agrupa os comandos extras: campos, busca de capas, favoritos, nota e letras.</summary>
        private bool TryHandleMoreCommands(ClientConnection client, Dictionary<string, object> msg, string cmd,
            out bool ok, out string error)
        {
            if (TryHandleFieldCommand(client, msg, cmd, out ok, out error)) return true;
            if (TryHandleCoverSearchCommand(client, msg, cmd, out ok, out error)) return true;

            ok = true;
            error = null;

            switch (cmd)
            {
                case "set_favorite":
                    {
                        // Favorito = "Love" do MusicBee (valor "L"; vazio remove).
                        string[] urls = GetStringList(msg, "urls");
                        bool favorite = GetBool(msg, "value");
                        ok = SetFavorite(urls, favorite, out error);
                        return true;
                    }

                case "set_ban":
                    {
                        // Banir = valor "B" no campo Love/Ban do MusicBee (vazio remove).
                        string[] urls = GetStringList(msg, "urls");
                        bool ban = GetBool(msg, "value");
                        ok = SetBan(urls, ban, out error);
                        return true;
                    }

                case "quit_musicbee":
                    {
                        // Fecha o MusicBee normalmente (como clicar no X). Usado pela opção "fechar o MusicBee ao sair" do app.
                        Log("Pedido do app para fechar o MusicBee.");
                        try { System.Diagnostics.Process.GetCurrentProcess().CloseMainWindow(); }
                        catch (Exception ex) { Log("Não consegui fechar o MusicBee: " + ex.Message); ok = false; error = "close_failed"; }
                        return true;
                    }

                case "set_rating":
                    {
                        // value: "0" a "5" (aceita meio ponto, ex.: "3.5"). "0" ou vazio remove a nota.
                        string[] urls = GetStringList(msg, "urls");
                        string value = GetString(msg, "value") ?? "";

                        double parsed;
                        if (value.Length > 0 &&
                            (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) || parsed < 0 || parsed > 5))
                        {
                            ok = false;
                            error = "invalid_rating";
                            return true;
                        }

                        if (value == "0") value = "";
                        ok = QuickTagEdit(urls, MetaDataType.Rating, value, "rating", out error);
                        return true;
                    }

                case "get_lyrics":
                    {
                        string url = GetString(msg, "url");
                        string playing = mbApiInterface.NowPlaying_GetFileUrl();
                        if (string.IsNullOrEmpty(url)) url = playing;
                        if (string.IsNullOrEmpty(url)) { ok = false; error = "no_track"; return true; }

                        SendTo(client, BuildLyrics(url, url == playing));
                        return true;
                    }

                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------
        // Favorito ("Love" do MusicBee): L = amado, B = banido, vazio = nada
        // ------------------------------------------------------------------

        /// <summary>Tolerante: aceita "L", "Love", "love"... mas não "B"/"Ban".</summary>
        private static bool IsLoved(string value)
        {
            return !string.IsNullOrEmpty(value) && value.TrimStart().StartsWith("L", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBanned(string value)
        {
            return !string.IsNullOrEmpty(value) && value.TrimStart().StartsWith("B", StringComparison.OrdinalIgnoreCase);
        }

        private bool SetBan(string[] urls, bool ban, out string error)
        {
            error = null;
            if (urls.Length == 0) { error = "missing_urls"; return false; }

            string playing = mbApiInterface.NowPlaying_GetFileUrl();
            bool touchedCurrent = false;
            List<string> failed = new List<string>();

            foreach (string url in urls)
            {
                bool done = false;
                try
                {
                    bool setOk = mbApiInterface.Library_SetFileTag(url, MetaDataType.RatingLove, ban ? "B" : "");
                    bool commitOk = mbApiInterface.Library_CommitTagsToFile(url);
                    string readBack = mbApiInterface.Library_GetFileTag(url, MetaDataType.RatingLove);
                    done = IsBanned(readBack) == ban || (setOk && commitOk);
                    Log("Banir " + (ban ? "ligar" : "desligar") + " " + url + " -> set=" + setOk + " commit=" + commitOk + " leitura='" + readBack + "'");
                }
                catch (Exception ex)
                {
                    Log("Banir falhou: " + ex.Message);
                }

                if (done) { if (url == playing) touchedCurrent = true; }
                else failed.Add(url);
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "quick_edit_done";
            m["kind"] = "ban";
            m["value"] = ban;
            m["urls"] = urls;
            m["failed"] = failed;
            Broadcast(m);

            if (touchedCurrent) Broadcast(BuildState());
            if (failed.Count > 0) { error = "tag_write_failed"; return false; }
            return true;
        }

        private bool SetFavorite(string[] urls, bool favorite, out string error)
        {
            error = null;
            if (urls.Length == 0) { error = "missing_urls"; return false; }
            if (urls.Length > MaxQuickEditFiles) { error = "too_many_files"; return false; }

            string playing = mbApiInterface.NowPlaying_GetFileUrl();
            bool touchedCurrent = false;
            List<string> failed = new List<string>();
            List<Dictionary<string, object>> details = new List<Dictionary<string, object>>();

            foreach (string url in urls)
            {
                List<string> trail = new List<string>();
                string readBack = null;
                bool done = false;

                // Para favoritar tenta "L"; só tenta "Love" se o MusicBee recusar a gravação.
                string[] attempts = favorite ? new[] { "L", "Love" } : new[] { "" };
                for (int i = 0; i < attempts.Length && !done; i++)
                {
                    bool setOk = false, commitOk = false;
                    try
                    {
                        setOk = mbApiInterface.Library_SetFileTag(url, MetaDataType.RatingLove, attempts[i]);
                        commitOk = mbApiInterface.Library_CommitTagsToFile(url);
                        readBack = mbApiInterface.Library_GetFileTag(url, MetaDataType.RatingLove);
                    }
                    catch (Exception ex)
                    {
                        trail.Add("exceção: " + ex.Message);
                    }

                    trail.Add("valor '" + attempts[i] + "': set=" + setOk + " commit=" + commitOk + " leitura='" + readBack + "'");

                    bool confirmed = IsLoved(readBack) == favorite;
                    if (confirmed || (setOk && commitOk)) done = true; // gravou; a leitura pode só demorar a refletir
                }

                Log("Favorito " + (favorite ? "ligar" : "desligar") + " " + url + " -> " + string.Join(" | ", trail.ToArray()));

                Dictionary<string, object> d = new Dictionary<string, object>();
                d["url"] = url;
                d["ok"] = done;
                d["now"] = readBack;
                d["trail"] = trail;
                details.Add(d);

                if (done) { if (url == playing) touchedCurrent = true; }
                else failed.Add(url);
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "quick_edit_done";
            m["kind"] = "favorite";
            m["value"] = favorite;
            m["urls"] = urls;
            m["failed"] = failed;
            m["details"] = details;
            Broadcast(m);

            if (touchedCurrent) Broadcast(BuildState());

            if (failed.Count > 0)
            {
                error = "favorite_failed";
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Nota: gravação direta, sem backup nem job (são cliques frequentes)
        // ------------------------------------------------------------------

        private bool QuickTagEdit(string[] urls, MetaDataType field, string value, string kind, out string error)
        {
            error = null;
            if (urls.Length == 0) { error = "missing_urls"; return false; }
            if (urls.Length > MaxQuickEditFiles) { error = "too_many_files"; return false; }

            string playing = mbApiInterface.NowPlaying_GetFileUrl();
            bool touchedCurrent = false;
            List<string> failed = new List<string>();

            foreach (string url in urls)
            {
                try
                {
                    if (mbApiInterface.Library_SetFileTag(url, field, value) && mbApiInterface.Library_CommitTagsToFile(url))
                    {
                        if (url == playing) touchedCurrent = true;
                    }
                    else
                    {
                        failed.Add(url);
                    }
                }
                catch (Exception ex)
                {
                    failed.Add(url);
                    Log("QuickTagEdit(" + kind + ") " + url + ": " + ex.Message);
                }
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "quick_edit_done";
            m["kind"] = kind;
            m["value"] = value;
            m["urls"] = urls;
            m["failed"] = failed;
            Broadcast(m);

            if (touchedCurrent) Broadcast(BuildState());

            if (failed.Count > 0)
            {
                error = "failed:" + failed.Count;
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Letras
        // ------------------------------------------------------------------

        // Reúne todas as fontes de letra conhecidas. O app escolhe a melhor (sincronizada primeiro).
        private Dictionary<string, object> BuildLyrics(string url, bool isNowPlaying)
        {
            List<Dictionary<string, object>> candidates = new List<Dictionary<string, object>>();
            HashSet<string> seen = new HashSet<string>();

            List<Dictionary<string, object>> sources = new List<Dictionary<string, object>>();

            Action<string, string> add = (source, text) =>
            {
                Dictionary<string, object> tried = new Dictionary<string, object>();
                tried["source"] = source;
                tried["chars"] = text == null ? 0 : text.Length;
                sources.Add(tried);

                if (string.IsNullOrWhiteSpace(text)) return;
                if (text.Length > MaxLyricsChars) text = text.Substring(0, MaxLyricsChars);

                string key = text.Trim();
                if (!seen.Add(key)) return; // mesma letra vinda de duas fontes

                Dictionary<string, object> c = new Dictionary<string, object>();
                c["source"] = source;
                c["text"] = text;
                candidates.Add(c);
            };

            add("library_synced", Attempt(() => mbApiInterface.Library_GetLyrics(url, LyricsType.Synchronised)));

            foreach (string ext in SyncedSidecarExtensions)
                add("file" + ext, ReadSidecar(url, ext));

            add("tag", Attempt(() => mbApiInterface.Library_GetFileTag(url, MetaDataType.Lyrics)));

            if (isNowPlaying)
            {
                add("downloaded", Attempt(() => mbApiInterface.NowPlaying_GetDownloadedLyrics()));
                add("now_playing", Attempt(() => mbApiInterface.NowPlaying_GetLyrics()));
            }

            add("library_unsynced", Attempt(() => mbApiInterface.Library_GetLyrics(url, LyricsType.UnSynchronised)));

            foreach (string ext in PlainSidecarExtensions)
                add("file" + ext, ReadSidecar(url, ext));

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "lyrics";
            m["url"] = url;
            m["candidates"] = candidates;
            m["sources"] = sources; // tudo o que foi consultado, mesmo as fontes vazias (para diagnóstico)

            StringBuilder summary = new StringBuilder();
            foreach (Dictionary<string, object> s in sources) summary.Append(s["source"]).Append('=').Append(s["chars"]).Append(' ');
            Log("Letras de " + url + ": " + summary.ToString().Trim());
            return m;
        }

        private static string Attempt(Func<string> f)
        {
            try { return f(); }
            catch { return null; }
        }

        private static string ReadSidecar(string audioPath, string extension)
        {
            try
            {
                if (string.IsNullOrEmpty(audioPath) || !Path.IsPathRooted(audioPath)) return null;

                string path = Path.ChangeExtension(audioPath, extension);
                if (!File.Exists(path)) path = audioPath + extension;
                if (!File.Exists(path)) return null;

                return ReadTextSmart(path);
            }
            catch
            {
                return null;
            }
        }

        // Detecta BOM; sem BOM tenta UTF-8 estrito e cai para Windows-1252 (arquivos .lrc antigos).
        private static string ReadTextSmart(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length == 0 || b.Length > 2 * 1024 * 1024) return null;

            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);

            try
            {
                return new UTF8Encoding(false, true).GetString(b);
            }
            catch
            {
                return Encoding.GetEncoding(1252).GetString(b);
            }
        }
    }
}
