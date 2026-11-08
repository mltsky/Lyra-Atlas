using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MusicBeePlugin
{
    // Busca de capas na internet: o app recebe várias opções com miniatura e escolhe uma.
    // O download da imagem escolhida e a gravação nos arquivos acontecem aqui no plugin.
    public partial class Plugin
    {
        private const string HttpUserAgent = "HtpcBridge/0.4 (MusicBee plugin; local use)";
        private const int MaxCandidatesPerSource = 6;

        private static readonly string[] AllCoverSources = { "itunes", "deezer", "musicbrainz", "audiodb", "wikipedia" };

        // Lojas do iTunes consultadas: muitos álbuns japoneses, coreanos e taiwaneses só existem na loja do próprio país
        private static readonly string[] ItunesCountries = { "us", "jp", "kr", "tw", "br", "gb" };

        private sealed class CoverCandidate
        {
            public string Id;
            public string Source;
            public string Title;
            public string Artist;
            public string Year;
            public string SizeHint;
            public string PreviewUrl;
            public string[] FullUrls; // tenta em ordem até uma funcionar
        }

        private readonly Dictionary<string, CoverCandidate> coverCandidates = new Dictionary<string, CoverCandidate>();
        private readonly object coverLock = new object();
        private int coverRequestCounter;

        static Plugin()
        {
            // O MusicBee pode rodar com um padrão antigo; garante TLS 1.2 para as APIs de capas.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        private bool TryHandleCoverSearchCommand(ClientConnection client, Dictionary<string, object> msg, string cmd,
            out bool ok, out string error)
        {
            ok = true;
            error = null;

            switch (cmd)
            {
                case "search_covers":
                    {
                        string artist = (GetString(msg, "artist") ?? "").Trim();
                        string album = (GetString(msg, "album") ?? "").Trim();
                        if (artist.Length == 0 && album.Length == 0) { ok = false; error = "missing_query"; return true; }

                        List<string> sources = new List<string>();
                        foreach (string s in GetStringList(msg, "sources"))
                        {
                            if (Array.IndexOf(AllCoverSources, s) >= 0 && !sources.Contains(s)) sources.Add(s);
                        }
                        if (sources.Count == 0) sources.AddRange(AllCoverSources);

                        string requestId = "cs" + (++coverRequestCounter).ToString(CultureInfo.InvariantCulture);
                        lock (coverLock)
                        {
                            if (coverCandidates.Count > 300) coverCandidates.Clear();
                        }

                        Dictionary<string, object> started = new Dictionary<string, object>();
                        started["type"] = "cover_search_started";
                        started["request_id"] = requestId;
                        started["sources"] = sources;
                        SendTo(client, started);

                        List<Task> tasks = new List<Task>();
                        foreach (string src in sources)
                        {
                            string source = src; // cópia para a closure
                            tasks.Add(Task.Run(() => RunCoverSource(client, requestId, source, artist, album)));
                        }

                        Task.WhenAll(tasks).ContinueWith(t =>
                        {
                            Dictionary<string, object> done = new Dictionary<string, object>();
                            done["type"] = "cover_search_done";
                            done["request_id"] = requestId;
                            SendJsonFromBackground(client, done);
                        });
                        return true;
                    }

                case "apply_cover":
                    {
                        string id = GetString(msg, "candidate_id");
                        string[] urls = GetStringList(msg, "urls");
                        if (urls.Length == 0) { ok = false; error = "missing_urls"; return true; }
                        if (urls.Length > MaxBatchFiles) { ok = false; error = "too_many_files"; return true; }
                        if (tagJob != null) { ok = false; error = "busy"; return true; }

                        CoverCandidate candidate = null;
                        lock (coverLock)
                        {
                            if (id != null) coverCandidates.TryGetValue(id, out candidate);
                        }
                        if (candidate == null) { ok = false; error = "unknown_candidate"; return true; }

                        Task.Run(() => DownloadAndApplyCover(client, candidate, urls));
                        return true;
                    }

                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------
        // Busca (roda em thread de fundo; não toca na API do MusicBee)
        // ------------------------------------------------------------------

        private void RunCoverSource(ClientConnection client, string requestId, string source, string artist, string album)
        {
            List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();
            string failure = null;

            try
            {
                List<CoverCandidate> found;
                switch (source)
                {
                    case "itunes": found = SearchItunes(artist, album); break;
                    case "deezer": found = SearchDeezer(artist, album); break;
                    case "audiodb": found = SearchAudioDb(artist, album); break;
                    case "wikipedia": found = SearchWikipedia(artist, album); break;
                    default: found = SearchMusicBrainz(artist, album); break;
                }

                int index = 0;
                foreach (CoverCandidate c in found)
                {
                    if (results.Count >= MaxCandidatesPerSource) break;

                    try
                    {
                        byte[] raw = HttpGetBytes(c.PreviewUrl, 10000, 8 * 1024 * 1024);
                        byte[] preview = ResizeToJpeg(raw, 300);

                        c.Id = requestId + "-" + source + "-" + (index++);
                        lock (coverLock) { coverCandidates[c.Id] = c; }

                        Dictionary<string, object> item = new Dictionary<string, object>();
                        item["id"] = c.Id;
                        item["source"] = c.Source;
                        item["title"] = c.Title;
                        item["artist"] = c.Artist;
                        item["year"] = c.Year;
                        item["size_hint"] = c.SizeHint;
                        item["preview"] = Convert.ToBase64String(preview);
                        results.Add(item);
                    }
                    catch
                    {
                        // sem miniatura utilizável (ex.: capa inexistente no Cover Art Archive): descarta
                    }
                }
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                Log("Busca de capas (" + source + "): " + ex.Message);
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "cover_candidates";
            m["request_id"] = requestId;
            m["source"] = source;
            m["candidates"] = results;
            if (failure != null) m["error"] = failure;
            SendJsonFromBackground(client, m);
        }

        private List<CoverCandidate> SearchItunes(string artist, string album)
        {
            string term = (artist + " " + album).Trim();
            List<CoverCandidate> list = new List<CoverCandidate>();
            HashSet<string> seen = new HashSet<string>();

            foreach (string country in ItunesCountries)
            {
                object root;
                try
                {
                    string url = "https://itunes.apple.com/search?media=music&entity=album&limit=6&country=" + country
                                 + "&term=" + Uri.EscapeDataString(term);
                    root = JsonParse(HttpGetString(url, 10000));
                }
                catch
                {
                    continue; // uma loja fora do ar não derruba as outras
                }

                foreach (object r in JList(root, "results"))
                {
                    string art = JStr(r, "artworkUrl100");
                    if (art.Length == 0) continue;
                    if (!seen.Add(art.Replace("100x100bb", ""))) continue; // a mesma capa em outra loja

                    string release = JStr(r, "releaseDate");
                    CoverCandidate c = new CoverCandidate();
                    c.Source = "itunes";
                    c.Title = JStr(r, "collectionName");
                    c.Artist = JStr(r, "artistName");
                    c.Year = release.Length >= 4 ? release.Substring(0, 4) : "";
                    c.PreviewUrl = art.Replace("100x100bb", "300x300bb");
                    c.FullUrls = new[] { art.Replace("100x100bb", "1200x1200bb"), art.Replace("100x100bb", "600x600bb") };
                    c.SizeHint = "até 1200x1200";
                    list.Add(c);
                }

                if (list.Count >= MaxCandidatesPerSource) break;
            }
            return list;
        }

        // TheAudioDB: chave pública de teste; só acha se o artista e o álbum estiverem escritos como no banco deles
        private List<CoverCandidate> SearchAudioDb(string artist, string album)
        {
            List<CoverCandidate> list = new List<CoverCandidate>();
            if (artist.Length == 0 || album.Length == 0) return list;

            string url = "https://www.theaudiodb.com/api/v1/json/2/searchalbum.php?s=" + Uri.EscapeDataString(artist)
                         + "&a=" + Uri.EscapeDataString(album);
            object root = JsonParse(HttpGetString(url, 10000));
            foreach (object r in JList(root, "album"))
            {
                string hq = JStr(r, "strAlbumThumbHQ");
                string thumb = JStr(r, "strAlbumThumb");
                string full = hq.Length > 0 ? hq : thumb;
                if (full.Length == 0) continue;

                CoverCandidate c = new CoverCandidate();
                c.Source = "audiodb";
                c.Title = JStr(r, "strAlbum");
                c.Artist = JStr(r, "strArtist");
                c.Year = JStr(r, "intYearReleased");
                c.PreviewUrl = thumb.Length > 0 ? thumb + "/preview" : full;
                c.FullUrls = hq.Length > 0 && thumb.Length > 0 ? new[] { hq, thumb } : new[] { full };
                c.SizeHint = "";
                list.Add(c);
            }
            return list;
        }

        // Wikipedia: a imagem principal da página do álbum (quase sempre a capa); busca também no idioma do nome
        private List<CoverCandidate> SearchWikipedia(string artist, string album)
        {
            List<CoverCandidate> list = new List<CoverCandidate>();
            if (album.Length == 0) return list;

            foreach (string lang in WikiLanguagesFor(artist + " " + album))
            {
                object root;
                try
                {
                    string url = "https://" + lang + ".wikipedia.org/w/api.php?action=query&format=json&generator=search&gsrlimit=4"
                                 + "&gsrsearch=" + Uri.EscapeDataString(album + " " + artist + " album")
                                 + "&prop=pageimages&piprop=thumbnail&pithumbsize=1000";
                    root = JsonParse(HttpGetString(url, 10000));
                }
                catch
                {
                    continue;
                }

                Dictionary<string, object> pages = JGet(JGet(root, "query"), "pages") as Dictionary<string, object>;
                if (pages == null) continue;

                foreach (KeyValuePair<string, object> page in pages)
                {
                    string title = JStr(page.Value, "title");
                    if (title.IndexOf(album, StringComparison.OrdinalIgnoreCase) < 0) continue; // só páginas do álbum procurado

                    string thumb = JStr(JGet(page.Value, "thumbnail"), "source");
                    if (thumb.Length == 0) continue;

                    CoverCandidate c = new CoverCandidate();
                    c.Source = "wikipedia";
                    c.Title = title;
                    c.Artist = artist;
                    c.Year = "";
                    c.PreviewUrl = System.Text.RegularExpressions.Regex.Replace(thumb, @"/\d+px-", "/300px-");
                    c.FullUrls = new[] { thumb };
                    c.SizeHint = "";
                    list.Add(c);
                }

                if (list.Count >= MaxCandidatesPerSource) break;
            }
            return list;
        }

        private static string[] WikiLanguagesFor(string text)
        {
            List<string> langs = new List<string>();
            langs.Add("en");
            bool kana = false, hangul = false, han = false;
            foreach (char ch in text)
            {
                if (ch >= '\u3040' && ch <= '\u30FF') kana = true;
                else if (ch >= '\uAC00' && ch <= '\uD7AF') hangul = true;
                else if (ch >= '\u4E00' && ch <= '\u9FFF') han = true;
            }
            if (kana) langs.Add("ja");
            if (hangul) langs.Add("ko");
            if (han)
            {
                langs.Add("zh");
                if (!langs.Contains("ja")) langs.Add("ja");
            }
            return langs.ToArray();
        }

        private List<CoverCandidate> SearchDeezer(string artist, string album)
        {
            List<string> queries = new List<string>();
            if (artist.Length > 0 && album.Length > 0)
                queries.Add("artist:\"" + artist.Replace("\"", " ") + "\" album:\"" + album.Replace("\"", " ") + "\"");
            queries.Add((artist + " " + album).Trim());

            List<CoverCandidate> list = new List<CoverCandidate>();
            foreach (string q in queries)
            {
                string url = "https://api.deezer.com/search/album?limit=8&q=" + Uri.EscapeDataString(q);
                object root = JsonParse(HttpGetString(url, 10000));

                foreach (object r in JList(root, "data"))
                {
                    string xl = JStr(r, "cover_xl");
                    string big = JStr(r, "cover_big");
                    string medium = JStr(r, "cover_medium");
                    if (xl.Length == 0 && big.Length == 0) continue;

                    CoverCandidate c = new CoverCandidate();
                    c.Source = "deezer";
                    c.Title = JStr(r, "title");
                    c.Artist = JStr(JGet(r, "artist"), "name");
                    c.Year = "";
                    c.PreviewUrl = medium.Length > 0 ? medium : big;
                    c.FullUrls = new[] { xl.Length > 0 ? xl : big, big };
                    c.SizeHint = "1000x1000";
                    list.Add(c);
                }

                if (list.Count > 0) break;
            }
            return list;
        }

        private List<CoverCandidate> SearchMusicBrainz(string artist, string album)
        {
            StringBuilder q = new StringBuilder();
            if (album.Length > 0) q.Append("releasegroup:\"").Append(album.Replace("\"", " ")).Append("\"");
            if (album.Length > 0 && artist.Length > 0) q.Append(" AND ");
            if (artist.Length > 0) q.Append("artist:\"").Append(artist.Replace("\"", " ")).Append("\"");

            string url = "https://musicbrainz.org/ws/2/release-group/?fmt=json&limit=8&query=" + Uri.EscapeDataString(q.ToString());
            object root = JsonParse(HttpGetString(url, 12000));

            List<CoverCandidate> list = new List<CoverCandidate>();
            foreach (object r in JList(root, "release-groups"))
            {
                string id = JStr(r, "id");
                if (id.Length == 0) continue;

                List<string> names = new List<string>();
                foreach (object credit in JList(r, "artist-credit"))
                {
                    string n = JStr(credit, "name");
                    if (n.Length == 0) n = JStr(JGet(credit, "artist"), "name");
                    if (n.Length > 0) names.Add(n);
                }

                string type = JStr(r, "primary-type");
                string date = JStr(r, "first-release-date");
                string baseUrl = "https://coverartarchive.org/release-group/" + id + "/";

                CoverCandidate c = new CoverCandidate();
                c.Source = "musicbrainz";
                c.Title = JStr(r, "title") + (type.Length > 0 ? " [" + type + "]" : "");
                c.Artist = string.Join(", ", names.ToArray());
                c.Year = date.Length >= 4 ? date.Substring(0, 4) : "";
                c.PreviewUrl = baseUrl + "front-250";
                c.FullUrls = new[] { baseUrl + "front-1200", baseUrl + "front-500", baseUrl + "front" };
                c.SizeHint = "até 1200x1200";
                list.Add(c);
            }
            return list;
        }

        // ------------------------------------------------------------------
        // Aplicar a capa escolhida
        // ------------------------------------------------------------------

        private void DownloadAndApplyCover(ClientConnection client, CoverCandidate candidate, string[] urls)
        {
            byte[] data = null;
            int width = 0, height = 0;
            string lastError = "download_failed";

            foreach (string fullUrl in candidate.FullUrls)
            {
                try
                {
                    byte[] bytes = HttpGetBytes(fullUrl, 25000, MaxCoverBytes);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    using (Image img = Image.FromStream(ms))
                    {
                        width = img.Width;
                        height = img.Height;
                    }
                    data = bytes;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            if (data == null)
            {
                Dictionary<string, object> fail = new Dictionary<string, object>();
                fail["type"] = "cover_apply_failed";
                fail["candidate_id"] = candidate.Id;
                fail["error"] = lastError;
                SendJsonFromBackground(client, fail);
                return;
            }

            Dictionary<string, object> info = new Dictionary<string, object>();
            info["type"] = "cover_downloaded";
            info["candidate_id"] = candidate.Id;
            info["width"] = width;
            info["height"] = height;
            info["bytes"] = data.Length;
            SendJsonFromBackground(client, info);

            byte[] finalData = data;
            PostToUi(() =>
            {
                TagJob job = NewTagJob("set_cover", client, true);
                job.CoverData = finalData;
                foreach (string u in urls)
                {
                    JobItem item = new JobItem();
                    item.Url = u;
                    job.Items.Add(item);
                }

                string startError;
                if (!StartTagJob(job, out startError))
                {
                    Dictionary<string, object> fail = new Dictionary<string, object>();
                    fail["type"] = "cover_apply_failed";
                    fail["candidate_id"] = candidate.Id;
                    fail["error"] = startError;
                    SendTo(client, fail);
                }
            });
        }

        // ------------------------------------------------------------------
        // HTTP e JSON (usados só em threads de fundo)
        // ------------------------------------------------------------------

        private static byte[] HttpGetBytes(string url, int timeoutMs, int maxBytes)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = HttpUserAgent;
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AllowAutoRedirect = true;
            request.Accept = "*/*";

            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buffer = new byte[32768];
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > maxBytes) throw new Exception("too_large");
                }
                return ms.ToArray();
            }
        }

        private static string HttpGetString(string url, int timeoutMs)
        {
            return Encoding.UTF8.GetString(HttpGetBytes(url, timeoutMs, 4 * 1024 * 1024));
        }

        // Serializer próprio: estas chamadas não rodam na thread de UI.
        private void SendJsonFromBackground(ClientConnection client, Dictionary<string, object> message)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            client.SendAsync(serializer.Serialize(message));
        }

        private static object JsonParse(string text)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return serializer.DeserializeObject(text);
        }

        private static object JGet(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        private static string JStr(object o, string key)
        {
            object v = JGet(o, key);
            return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static IEnumerable<object> JList(object o, string key)
        {
            IEnumerable e = JGet(o, key) as IEnumerable;
            if (e == null || e is string) yield break;
            foreach (object x in e) yield return x;
        }
    }
}
