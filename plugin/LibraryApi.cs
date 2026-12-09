using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Web.Script.Serialization;

namespace MusicBeePlugin
{
    // Passo 2: biblioteca, fila, playlists e capas em miniatura.
    public partial class Plugin
    {
        private const int MaxTracksPerPage = 1000;

        // Cache da lista de arquivos da biblioteca (só URLs; as tags são lidas por página).
        private string[] libraryFiles;

        // A ordem aqui precisa bater com os índices usados em TrackDict().
        private static readonly MetaDataType[] BaseTrackFields =
        {
            MetaDataType.TrackTitle,   // 0
            MetaDataType.Artist,       // 1
            MetaDataType.Album,        // 2
            MetaDataType.AlbumArtist,  // 3
            MetaDataType.Year,         // 4
            MetaDataType.Genre,        // 5
            MetaDataType.TrackNo,      // 6
            MetaDataType.DiscNo,       // 7
            MetaDataType.Rating,       // 8
            MetaDataType.RatingLove    // 9
        };

        // Campos base + (se configurados no MusicBee) o nome do disco e o tipo de lançamento.
        private MetaDataType[] trackFieldsCache;
        private int discNameIndex = -1;
        private int releaseTypeIndex = -1;
        private int mediaTypeIndex = -1;

        private MetaDataType[] TrackFields
        {
            get
            {
                if (trackFieldsCache != null) return trackFieldsCache;
                if (!extraResolved) ResolveExtraFields();

                List<MetaDataType> list = new List<MetaDataType>(BaseTrackFields);
                discNameIndex = -1;
                releaseTypeIndex = -1;
                mediaTypeIndex = -1;

                MetaDataType slot;
                if (extraFields.TryGetValue("disc_name", out slot)) { discNameIndex = list.Count; list.Add(slot); }
                if (extraFields.TryGetValue("release_type", out slot)) { releaseTypeIndex = list.Count; list.Add(slot); }
                if (extraFields.TryGetValue("media_type", out slot)) { mediaTypeIndex = list.Count; list.Add(slot); }

                trackFieldsCache = list.ToArray();
                return trackFieldsCache;
            }
        }

        /// <summary>Retorna true se o comando era de biblioteca/fila/playlist e foi tratado aqui.</summary>
        private bool TryHandleLibraryCommand(ClientConnection client, Dictionary<string, object> msg, string cmd,
            out bool ok, out string error)
        {
            ok = true;
            error = null;

            switch (cmd)
            {
                // ---------------- Biblioteca ----------------
                case "get_tracks":
                    {
                        int offset = Math.Max(0, (int)GetNumber(msg, "offset", 0));
                        int limit = Math.Max(1, Math.Min(MaxTracksPerPage, (int)GetNumber(msg, "limit", 300)));

                        if (GetBool(msg, "refresh") || libraryFiles == null) LoadLibraryFiles();

                        List<Dictionary<string, object>> tracks = new List<Dictionary<string, object>>();
                        int end = Math.Min(libraryFiles.Length, offset + limit);
                        for (int i = offset; i < end; i++) tracks.Add(LibraryTrackInfo(libraryFiles[i]));

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "tracks";
                        m["offset"] = offset;
                        m["total"] = libraryFiles.Length;
                        m["tracks"] = tracks;
                        SendTo(client, m);
                        return true;
                    }

                case "export_library":
                    {
                        // Tudo o que o MusicBee sabe de cada música (todas as tags, nota, amor, contagens e datas), para o app
                        // importar a biblioteca para a dele. Em páginas, como get_tracks.
                        int offset = Math.Max(0, (int)GetNumber(msg, "offset", 0));
                        int limit = Math.Max(1, Math.Min(MaxTracksPerPage, (int)GetNumber(msg, "limit", 300)));
                        if (GetBool(msg, "refresh") || libraryFiles == null) LoadLibraryFiles();

                        List<KeyValuePair<string, MetaDataType>> fields = new List<KeyValuePair<string, MetaDataType>>();
                        foreach (KeyValuePair<string, MetaDataType> kv in AllEditableFields())
                        {
                            if (kv.Key != "lyrics") fields.Add(kv);
                        }

                        List<Dictionary<string, object>> tracks = new List<Dictionary<string, object>>();
                        int end = Math.Min(libraryFiles.Length, offset + limit);
                        for (int i = offset; i < end; i++)
                        {
                            string url = libraryFiles[i];
                            Dictionary<string, object> tags = new Dictionary<string, object>();
                            foreach (KeyValuePair<string, MetaDataType> kv in fields)
                            {
                                try { tags[kv.Key] = mbApiInterface.Library_GetFileTag(url, kv.Value) ?? ""; }
                                catch { }
                            }

                            Dictionary<string, object> t = new Dictionary<string, object>();
                            t["url"] = url;
                            t["tags"] = tags;
                            t["play_count"] = SafeProperty(url, FilePropertyType.PlayCount);
                            t["skip_count"] = SafeProperty(url, FilePropertyType.SkipCount);
                            t["last_played"] = IsoDate(SafeProperty(url, FilePropertyType.LastPlayed));
                            t["date_added"] = IsoDate(SafeProperty(url, FilePropertyType.DateAdded));
                            tracks.Add(t);
                        }

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "library_export";
                        m["offset"] = offset;
                        m["total"] = libraryFiles.Length;
                        m["tracks"] = tracks;
                        SendTo(client, m);
                        return true;
                    }

                case "get_tracks_info":
                    {
                        string[] urls = GetStringList(msg, "urls");
                        List<Dictionary<string, object>> tracks = new List<Dictionary<string, object>>();
                        foreach (string u in urls) tracks.Add(LibraryTrackInfo(u));

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "tracks_info";
                        m["tracks"] = tracks;
                        SendTo(client, m);
                        return true;
                    }

                case "get_cover":
                    {
                        string url = GetString(msg, "url");
                        int size = Math.Max(32, Math.Min(1200, (int)GetNumber(msg, "size", 300)));
                        if (url == null) { ok = false; error = "missing_url"; return true; }

                        PictureLocations locations;
                        string pictureUrl;
                        byte[] data;
                        bool got = mbApiInterface.Library_GetArtworkEx(url, 0, true, out locations, out pictureUrl, out data);
                        SendCoverAsync(client, url, size, got ? data : null);
                        return true;
                    }

                // ---------------- Fila (Now Playing) ----------------
                case "get_queue":
                    {
                        int offset = Math.Max(0, (int)GetNumber(msg, "offset", 0));
                        int limit = Math.Max(1, Math.Min(2000, (int)GetNumber(msg, "limit", 500)));

                        List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
                        bool exhausted = false;
                        for (int i = offset; i < offset + limit; i++)
                        {
                            string u = mbApiInterface.NowPlayingList_GetListFileUrl(i);
                            if (string.IsNullOrEmpty(u)) { exhausted = true; break; }
                            Dictionary<string, object> t = QueueTrackInfo(i, u);
                            t["length"] = TrackLength(u);
                            t["index"] = i;
                            items.Add(t);
                        }

                        bool hasMore = !exhausted && !string.IsNullOrEmpty(mbApiInterface.NowPlayingList_GetListFileUrl(offset + limit));

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "queue";
                        m["offset"] = offset;
                        m["current_index"] = mbApiInterface.NowPlayingList_GetCurrentIndex();
                        m["has_more"] = hasMore;
                        m["tracks"] = items;
                        SendTo(client, m);
                        return true;
                    }

                case "play_now":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        ok = mbApiInterface.NowPlayingList_PlayNow(url);
                        return true;
                    }

                case "play_tracks":
                    {
                        // Substitui a fila pelas músicas (a partir de start_index) e começa a tocar.
                        string[] urls = GetStringList(msg, "urls");
                        int start = Math.Max(0, (int)GetNumber(msg, "start_index", 0));
                        if (urls.Length == 0 || start >= urls.Length) { ok = false; error = "missing_urls"; return true; }

                        if (urls.Length == 1)
                        {
                            ok = mbApiInterface.NowPlayingList_PlayNow(urls[0]);
                        }
                        else
                        {
                            // A fila fica com a lista inteira (as faixas ANTES da escolhida também, como se o álbum já viesse
                            // tocando) e começa na escolhida: PlayNow de uma faixa que já está na fila pula para ela.
                            mbApiInterface.NowPlayingList_Clear();
                            ok = mbApiInterface.NowPlayingList_QueueFilesLast(urls);
                            if (ok)
                            {
                                if (start == 0) ok = mbApiInterface.Player_PlayNextTrack();
                                else
                                {
                                    ok = mbApiInterface.NowPlayingList_PlayNow(urls[start]);
                                    Log("play_tracks: começa na " + start + "; tocando agora a de posição " + mbApiInterface.NowPlayingList_GetCurrentIndex());
                                }
                            }
                        }
                        return true;
                    }

                case "queue_next":
                    ok = mbApiInterface.NowPlayingList_QueueFilesNext(GetStringList(msg, "urls"));
                    return true;

                case "queue_last":
                    ok = mbApiInterface.NowPlayingList_QueueFilesLast(GetStringList(msg, "urls"));
                    return true;

                case "queue_clear":
                    ok = mbApiInterface.NowPlayingList_Clear();
                    return true;

                case "queue_remove":
                    ok = mbApiInterface.NowPlayingList_RemoveAt((int)GetNumber(msg, "index", -1));
                    return true;

                case "queue_move_item":
                    {
                        // Move UMA faixa da fila de "from" para a posição final "to" (reordenar no app).
                        int fromIndex = (int)GetNumber(msg, "from", -1);
                        int toIndex = (int)GetNumber(msg, "to", -1);

                        string method;
                        string moveError;
                        ok = MoveQueueItem(fromIndex, toIndex, out method, out moveError);
                        error = moveError;

                        Dictionary<string, object> result = new Dictionary<string, object>();
                        result["type"] = "queue_move_result";
                        result["ok"] = ok;
                        result["method"] = method;
                        result["error"] = moveError;
                        result["log_dir"] = dataDir;
                        SendTo(client, result);
                        return true;
                    }

                case "get_track_lengths":
                    {
                        // Durações só das faixas pedidas (a página de um álbum), para não pesar o carregamento da biblioteca inteira.
                        string[] urls = GetStringList(msg, "urls");
                        Dictionary<string, object> lengths = new Dictionary<string, object>();
                        for (int i = 0; i < urls.Length && i < 500; i++) lengths[urls[i]] = TrackLength(urls[i]);

                        Dictionary<string, object> reply = new Dictionary<string, object>();
                        reply["type"] = "track_lengths";
                        reply["lengths"] = lengths;
                        SendTo(client, reply);
                        return true;
                    }

                case "get_artist_picture":
                    {
                        string artist = GetString(msg, "artist") ?? "";
                        Dictionary<string, object> reply = new Dictionary<string, object>();
                        reply["type"] = "artist_picture";
                        reply["artist"] = artist;
                        reply["paths"] = FindArtistPictureUrls(artist);
                        SendTo(client, reply);
                        return true;
                    }

                case "queue_jump":
                    {
                        // Toca a faixa de posição "index". Com "keep": as faixas ANTERIORES não somem, vão para o fim da fila
                        // (a fila é rodada: index..fim, depois 0..index-1). Sem "keep", elas saem da lista (comportamento antigo).
                        int index = (int)GetNumber(msg, "index", -1);
                        bool keep = GetBool(msg, "keep");

                        // "in_place": a fila não muda, só a faixa que toca (PlayNow de uma faixa que já está na fila pula para ela)
                        if (GetBool(msg, "in_place"))
                        {
                            string target = index >= 0 ? mbApiInterface.NowPlayingList_GetListFileUrl(index) : null;
                            if (string.IsNullOrEmpty(target)) { ok = false; error = "no_such_index"; return true; }
                            ok = mbApiInterface.NowPlayingList_PlayNow(target);
                            Log("queue_jump (no lugar): " + index + "; tocando agora a de posição " + mbApiInterface.NowPlayingList_GetCurrentIndex());
                            return true;
                        }
                        List<string> rest = new List<string>();
                        for (int i = index; index >= 0 && i < index + 5000; i++)
                        {
                            string u = mbApiInterface.NowPlayingList_GetListFileUrl(i);
                            if (string.IsNullOrEmpty(u)) break;
                            rest.Add(u);
                        }

                        if (rest.Count == 0) { ok = false; error = "no_such_index"; return true; }

                        if (keep)
                        {
                            for (int i = 0; i < index && i < 5000; i++)
                            {
                                string u = mbApiInterface.NowPlayingList_GetListFileUrl(i);
                                if (string.IsNullOrEmpty(u)) break;
                                rest.Add(u);
                            }
                        }

                        if (rest.Count == 1)
                        {
                            ok = mbApiInterface.NowPlayingList_PlayNow(rest[0]);
                        }
                        else
                        {
                            mbApiInterface.NowPlayingList_Clear();
                            ok = mbApiInterface.NowPlayingList_QueueFilesLast(rest.ToArray());
                            if (ok) ok = mbApiInterface.Player_PlayNextTrack();
                        }
                        return true;
                    }

                case "queue_move":
                    ok = mbApiInterface.NowPlayingList_MoveFiles(GetIntList(msg, "from"), (int)GetNumber(msg, "to", 0));
                    return true;

                // ---------------- Playlists ----------------
                case "get_playlists":
                    {
                        List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                        if (mbApiInterface.Playlist_QueryPlaylists())
                        {
                            string p;
                            while (!string.IsNullOrEmpty(p = mbApiInterface.Playlist_QueryGetNextPlaylist()))
                            {
                                Dictionary<string, object> item = new Dictionary<string, object>();
                                item["url"] = p;
                                item["name"] = mbApiInterface.Playlist_GetName(p);
                                list.Add(item);
                            }
                        }

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "playlists";
                        m["playlists"] = list;
                        SendTo(client, m);
                        return true;
                    }

                case "get_playlist_tracks":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        int offset = Math.Max(0, (int)GetNumber(msg, "offset", 0));
                        int limit = Math.Max(1, Math.Min(MaxTracksPerPage, (int)GetNumber(msg, "limit", 300)));

                        string[] files;
                        if (!mbApiInterface.Playlist_QueryFilesEx(url, out files) || files == null) files = new string[0];

                        List<Dictionary<string, object>> tracks = new List<Dictionary<string, object>>();
                        int end = Math.Min(files.Length, offset + limit);
                        for (int i = offset; i < end; i++)
                        {
                            Dictionary<string, object> info = LibraryTrackInfo(files[i]);
                            info["length"] = TrackLength(files[i]);
                            tracks.Add(info);
                        }

                        Dictionary<string, object> m = new Dictionary<string, object>();
                        m["type"] = "playlist_tracks";
                        m["url"] = url;
                        m["offset"] = offset;
                        m["total"] = files.Length;
                        m["tracks"] = tracks;
                        SendTo(client, m);
                        return true;
                    }

                case "play_playlist":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        ok = mbApiInterface.Playlist_PlayNow(url);
                        return true;
                    }

                // ---------------- Playlists made and changed from the app ----------------
                case "playlist_create":
                    {
                        string name = GetString(msg, "name");
                        if (string.IsNullOrWhiteSpace(name)) { ok = false; error = "missing_name"; return true; }
                        string url = mbApiInterface.Playlist_CreatePlaylist("", name.Trim(), GetStringList(msg, "urls") ?? new string[0]);
                        ok = !string.IsNullOrEmpty(url);
                        SendPlaylistChanged(client, url);
                        return true;
                    }
                case "playlist_add":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        ok = mbApiInterface.Playlist_AppendFiles(url, GetStringList(msg, "urls") ?? new string[0]);
                        SendPlaylistChanged(client, url);
                        return true;
                    }
                case "playlist_remove":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        List<int> indices = new List<int>(GetIntList(msg, "indices") ?? new int[0]);
                        indices.Sort();
                        indices.Reverse();
                        ok = true;
                        foreach (int index in indices) ok &= mbApiInterface.Playlist_RemoveAt(url, index);
                        SendPlaylistChanged(client, url);
                        return true;
                    }
                case "playlist_rename":
                    {
                        // MusicBee has no rename: a new playlist with the same songs, then the old one goes
                        string url = GetString(msg, "url");
                        string name = GetString(msg, "name");
                        if (url == null || string.IsNullOrWhiteSpace(name)) { ok = false; error = "missing_url"; return true; }
                        string[] files;
                        if (!mbApiInterface.Playlist_QueryFilesEx(url, out files) || files == null) files = new string[0];
                        string created = mbApiInterface.Playlist_CreatePlaylist("", name.Trim(), files);
                        ok = !string.IsNullOrEmpty(created) && mbApiInterface.Playlist_DeletePlaylist(url);
                        SendPlaylistChanged(client, created);
                        return true;
                    }
                case "playlist_delete":
                    {
                        string url = GetString(msg, "url");
                        if (url == null) { ok = false; error = "missing_url"; return true; }
                        ok = mbApiInterface.Playlist_DeletePlaylist(url);
                        SendPlaylistChanged(client, null);
                        return true;
                    }

                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------
        // Leitura da biblioteca
        // ------------------------------------------------------------------

        private void LoadLibraryFiles()
        {
            string[] files = null;
            bool ok = false;

            try { ok = mbApiInterface.Library_QueryFilesEx("domain=Library", out files); } catch (Exception ex) { Log("QueryFilesEx(domain=Library): " + ex.Message); }

            if (!ok || files == null || files.Length == 0)
            {
                try { ok = mbApiInterface.Library_QueryFilesEx("", out files); } catch (Exception ex) { Log("QueryFilesEx(vazio): " + ex.Message); }
            }

            libraryFiles = (files != null) ? files : new string[0];
            Log("Biblioteca carregada: " + libraryFiles.Length + " arquivos");
        }

        /// <summary>Duração da faixa ("3:45"), vazia se o MusicBee não souber.</summary>
        private string SafeProperty(string url, FilePropertyType property)
        {
            try { return mbApiInterface.Library_GetFileProperty(url, property) ?? ""; }
            catch { return ""; }
        }

        // As datas do MusicBee vêm no formato do Windows; o app recebe ISO 8601 (UTC).
        private static string IsoDate(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            DateTime d;
            if (DateTime.TryParse(text, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.DateTimeStyles.AssumeLocal, out d) ||
                DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out d))
                return d.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            return "";
        }

        private string TrackLength(string url)
        {
            try { return mbApiInterface.Library_GetFileProperty(url, FilePropertyType.Duration) ?? ""; }
            catch { return ""; }
        }

        private Dictionary<string, object> LibraryTrackInfo(string url)
        {
            string[] r = null;
            bool got = false;
            try { got = mbApiInterface.Library_GetFileTags(url, TrackFields, out r); } catch { got = false; }

            if (!got || r == null || r.Length != TrackFields.Length)
            {
                r = new string[TrackFields.Length];
                for (int i = 0; i < TrackFields.Length; i++) r[i] = mbApiInterface.Library_GetFileTag(url, TrackFields[i]);
            }
            return TrackDict(url, r);
        }

        private Dictionary<string, object> QueueTrackInfo(int index, string url)
        {
            string[] r = null;
            bool got = false;
            try { got = mbApiInterface.NowPlayingList_GetFileTags(index, TrackFields, out r); } catch { got = false; }

            if (!got || r == null || r.Length != TrackFields.Length)
            {
                r = new string[TrackFields.Length];
                for (int i = 0; i < TrackFields.Length; i++) r[i] = mbApiInterface.NowPlayingList_GetFileTag(index, TrackFields[i]);
            }
            return TrackDict(url, r);
        }

        private Dictionary<string, object> TrackDict(string url, string[] r)
        {
            Dictionary<string, object> t = new Dictionary<string, object>();
            t["url"] = url;
            t["title"] = r[0];
            t["artist"] = r[1];
            t["album"] = r[2];
            t["album_artist"] = r[3];
            t["year"] = r[4];
            t["genre"] = r[5];
            t["track_no"] = r[6];
            t["disc_no"] = r[7];
            t["rating"] = r[8];
            t["favorite"] = IsLoved(r[9]);
            t["banned"] = IsBanned(r[9]);
            if (discNameIndex >= 0 && discNameIndex < r.Length && !string.IsNullOrEmpty(r[discNameIndex])) t["disc_name"] = r[discNameIndex];
            if (releaseTypeIndex >= 0 && releaseTypeIndex < r.Length && !string.IsNullOrEmpty(r[releaseTypeIndex])) t["release_type"] = r[releaseTypeIndex];
            if (mediaTypeIndex >= 0 && mediaTypeIndex < r.Length && !string.IsNullOrEmpty(r[mediaTypeIndex])) t["media_type"] = r[mediaTypeIndex];
            return t;
        }

        // ------------------------------------------------------------------
        // Capas em miniatura (a leitura usa a API; o redimensionamento roda fora da thread de UI)
        // ------------------------------------------------------------------

        private void SendCoverAsync(ClientConnection client, string url, int size, byte[] data)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                string base64 = null;
                try
                {
                    if (data != null && data.Length > 0) base64 = Convert.ToBase64String(ResizeToJpeg(data, size));
                }
                catch (Exception ex)
                {
                    Log("Capa: " + ex.Message);
                }

                Dictionary<string, object> m = new Dictionary<string, object>();
                m["type"] = "cover";
                m["url"] = url;
                m["size"] = size;
                m["data"] = base64;

                // Serializer próprio: esta thread não é a de UI.
                JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                client.SendAsync(serializer.Serialize(m));
            });
        }

        private static byte[] ResizeToJpeg(byte[] data, int maxSize)
        {
            using (MemoryStream input = new MemoryStream(data))
            using (Image source = Image.FromStream(input))
            {
                double scale = Math.Min(1.0, (double)maxSize / Math.Max(source.Width, source.Height));
                int w = Math.Max(1, (int)Math.Round(source.Width * scale));
                int h = Math.Max(1, (int)Math.Round(source.Height * scale));

                using (Bitmap bitmap = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(source, 0, 0, w, h);
                    }

                    ImageCodecInfo jpeg = null;
                    foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
                    {
                        if (codec.MimeType == "image/jpeg") jpeg = codec;
                    }

                    using (EncoderParameters parameters = new EncoderParameters(1))
                    using (MemoryStream output = new MemoryStream())
                    {
                        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                        bitmap.Save(output, jpeg, parameters);
                        return output.ToArray();
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // Helpers de JSON
        // ------------------------------------------------------------------

        private static double GetNumber(Dictionary<string, object> msg, string key, double fallback)
        {
            double d;
            return TryGetDouble(msg, key, out d) ? d : fallback;
        }

        private void SendPlaylistChanged(ClientConnection client, string url)
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "playlist_changed";
            m["url"] = url;
            SendTo(client, m);
        }

        private static string[] GetStringList(Dictionary<string, object> msg, string key)
        {
            List<string> result = new List<string>();
            object o;
            if (msg.TryGetValue(key, out o) && o != null && !(o is string))
            {
                IEnumerable items = o as IEnumerable;
                if (items != null)
                {
                    foreach (object item in items)
                    {
                        if (item != null) result.Add(Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
            }
            return result.ToArray();
        }

        private static int[] GetIntList(Dictionary<string, object> msg, string key)
        {
            List<int> result = new List<int>();
            foreach (string s in GetStringList(msg, key))
            {
                double d;
                if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                    result.Add((int)d);
            }
            return result.ToArray();
        }
    }
}
