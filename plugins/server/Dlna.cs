using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LyraServer;

/// <summary>
/// UPnP / DLNA (music only): the library as a UPnP media server, for TVs, receivers, streamers, Kodi, BubbleUPnP,
/// foobar2000... on the home network. It announces itself (SSDP), describes itself, and answers ContentDirectory's
/// Browse — Artists, Albums, Genres, Lyra's categories, each album's songs — with the songs' files (ranges: seeking) and
/// album pictures. No password (UPnP has none): it answers the home network only, whatever "Who can connect" says.
/// </summary>
public sealed class Dlna
{
    private const string Multicast = "239.255.255.250";
    private const int SsdpPort = 1900;
    private const string DeviceType = "urn:schemas-upnp-org:device:MediaServer:1";
    private const string ContentDirectory = "urn:schemas-upnp-org:service:ContentDirectory:1";
    private const string ConnectionManager = "urn:schemas-upnp-org:service:ConnectionManager:1";

    private readonly Server server;
    private readonly string uuid;
    private UdpClient? listener;
    private CancellationTokenSource? stop;
    private int updateId = 1;

    public Dlna(Server server)
    {
        this.server = server;
        // (the same id each time on this computer: renderers remember it)
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes("lyra-dlna|" + Environment.MachineName + "|" + Environment.UserName));
        uuid = new Guid(hash.AsSpan(0, 16)).ToString();
    }

    private MusicIndex Music => server.Music;
    private int Port => server.Settings.Port;

    // ---------------------------------------------------------------- announcing (SSDP)

    public void Start()
    {
        Stop();
        stop = new CancellationTokenSource();
        try
        {
            UdpClient udp = new(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, SsdpPort));
            foreach (string address in Server.Addresses())
                try { udp.JoinMulticastGroup(IPAddress.Parse(Multicast), IPAddress.Parse(address)); } catch { /* not that one */ }
            listener = udp;
            CancellationToken token = stop.Token;
            _ = Task.Run(() => ListenAsync(udp, token));
            _ = Task.Run(() => AnnounceAsync(token));
            Log.Write($"UPnP: announced as {server.Settings.Name} ({uuid})");
        }
        catch (Exception ex)
        {
            Log.Write("UPnP: " + ex.Message);
        }
    }

    public void Stop()
    {
        if (stop == null) return;
        try { SendAll("ssdp:byebye"); } catch { /* gone */ }
        stop.Cancel();
        try { listener?.Dispose(); } catch { /* closed */ }
        listener = null;
        stop = null;
    }

    private IEnumerable<string> Types => new[] { "upnp:rootdevice", "uuid:" + uuid, DeviceType, ContentDirectory, ConnectionManager };

    private static string Usn(string uuid, string type) => type.StartsWith("uuid:") ? type : $"uuid:{uuid}::{type}";

    private async Task AnnounceAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { SendAll("ssdp:alive"); } catch (Exception ex) { Log.Write("UPnP notify: " + ex.Message); }
            try { await Task.Delay(TimeSpan.FromMinutes(10), token); } catch { return; }
        }
    }

    /// <summary>NOTIFY on every network: alive (or byebye) for each of its types.</summary>
    private void SendAll(string nts)
    {
        foreach (string address in Server.Addresses())
        {
            try
            {
                using UdpClient send = new(new IPEndPoint(IPAddress.Parse(address), 0));
                foreach (string type in Types)
                {
                    StringBuilder m = new();
                    m.Append("NOTIFY * HTTP/1.1\r\n");
                    m.Append($"HOST: {Multicast}:{SsdpPort}\r\n");
                    m.Append("CACHE-CONTROL: max-age=1800\r\n");
                    m.Append($"LOCATION: http://{address}:{Port}/dlna/description.xml\r\n");
                    m.Append($"NT: {type}\r\n");
                    m.Append($"NTS: {nts}\r\n");
                    m.Append("SERVER: Windows/10 UPnP/1.0 Lyra/1.0\r\n");
                    m.Append($"USN: {Usn(uuid, type)}\r\n\r\n");
                    byte[] bytes = Encoding.ASCII.GetBytes(m.ToString());
                    send.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Parse(Multicast), SsdpPort));
                }
            }
            catch { /* that network */ }
        }
    }

    private async Task ListenAsync(UdpClient udp, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult got;
            try { got = await udp.ReceiveAsync(token); }
            catch { return; }
            string text = Encoding.ASCII.GetString(got.Buffer);
            if (!text.StartsWith("M-SEARCH", StringComparison.OrdinalIgnoreCase) || !text.Contains("ssdp:discover", StringComparison.OrdinalIgnoreCase)) continue;
            string st = Header(text, "ST");
            List<string> answer = st is "ssdp:all" ? Types.ToList() : Types.Where(t => t.Equals(st, StringComparison.OrdinalIgnoreCase)).ToList();
            if (answer.Count == 0) continue;
            string local = LocalAddressFor(got.RemoteEndPoint.Address);
            _ = Task.Run(async () =>
            {
                await Task.Delay(Random.Shared.Next(50, 400));
                try
                {
                    using UdpClient reply = new(new IPEndPoint(IPAddress.Parse(local), 0));
                    foreach (string type in answer)
                    {
                        StringBuilder m = new();
                        m.Append("HTTP/1.1 200 OK\r\n");
                        m.Append("CACHE-CONTROL: max-age=1800\r\n");
                        m.Append($"DATE: {DateTime.UtcNow:R}\r\n");
                        m.Append("EXT:\r\n");
                        m.Append($"LOCATION: http://{local}:{Port}/dlna/description.xml\r\n");
                        m.Append("SERVER: Windows/10 UPnP/1.0 Lyra/1.0\r\n");
                        m.Append($"ST: {type}\r\n");
                        m.Append($"USN: {Usn(uuid, type)}\r\n\r\n");
                        byte[] bytes = Encoding.ASCII.GetBytes(m.ToString());
                        await reply.SendAsync(bytes, bytes.Length, got.RemoteEndPoint);
                    }
                }
                catch { /* gone */ }
            });
        }
    }

    private static string Header(string message, string name)
    {
        foreach (string line in message.Split("\r\n"))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return line[(colon + 1)..].Trim();
        }
        return "";
    }

    /// <summary>This computer's address on the asker's network (the same first three numbers), or the first one.</summary>
    private static string LocalAddressFor(IPAddress remote)
    {
        List<string> mine = Server.Addresses();
        string prefix = string.Join('.', remote.MapToIPv4().ToString().Split('.').Take(3)) + ".";
        return mine.FirstOrDefault(a => a.StartsWith(prefix)) ?? mine.FirstOrDefault() ?? "127.0.0.1";
    }

    // ---------------------------------------------------------------- the web side

    public async Task HandleAsync(HttpContext context)
    {
        if (!server.LocalNetwork(context.Connection.RemoteIpAddress))
        {
            context.Response.StatusCode = 403;
            return;
        }
        string path = ((context.Request.RouteValues["path"] as string) ?? "").Trim('/');
        string host = context.Request.Host.Value ?? $"127.0.0.1:{Port}";
        switch (path)
        {
            case "description.xml":
                await Xml(context, Description());
                return;
            case "cds.xml":
                await Xml(context, ScpdContentDirectory);
                return;
            case "cms.xml":
                await Xml(context, ScpdConnectionManager);
                return;
            case "control/cds":
            case "control/cms":
                await ControlAsync(context, path.EndsWith("cds"), host);
                return;
        }
        if (path.StartsWith("event/"))
        {
            // (events aren't sent: a subscription is accepted, nothing more)
            context.Response.Headers["SID"] = "uuid:" + Guid.NewGuid();
            context.Response.Headers["TIMEOUT"] = "Second-1800";
            return;
        }
        if (path.StartsWith("media/"))
        {
            string id = Path.GetFileNameWithoutExtension(path[6..]);
            if (Music.GetSong(id) is not { } song || !File.Exists(song.Url)) { context.Response.StatusCode = 404; return; }
            context.Response.Headers["transferMode.dlna.org"] = "Streaming";
            context.Response.Headers["contentFeatures.dlna.org"] = "DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000";
            server.StreamChanged(1, "UPnP");
            try { await Results.File(song.Url, MediaFiles.ContentType(song.Suffix), enableRangeProcessing: true).ExecuteAsync(context); }
            finally { server.StreamChanged(-1, ""); }
            return;
        }
        if (path.StartsWith("art/"))
        {
            string id = Path.GetFileNameWithoutExtension(path[4..]);
            if (Music.GetAlbum(id) is not { } album) { context.Response.StatusCode = 404; return; }
            byte[]? bytes = server.Media.Picture(id, () => server.Media.AlbumPicture(album), server.Media.CoverSize(0, dlna: true));
            if (bytes == null) { context.Response.StatusCode = 404; return; }
            context.Response.ContentType = MediaFiles.PictureType(bytes);
            context.Response.Headers["contentFeatures.dlna.org"] = "DLNA.ORG_PN=JPEG_LRG;DLNA.ORG_OP=01;DLNA.ORG_FLAGS=00f00000000000000000000000000000";
            await context.Response.Body.WriteAsync(bytes);
            return;
        }
        context.Response.StatusCode = 404;
    }

    private static async Task Xml(HttpContext context, string xml)
    {
        context.Response.ContentType = "text/xml; charset=\"utf-8\"";
        await context.Response.WriteAsync(xml);
    }

    private string Description() => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <root xmlns="urn:schemas-upnp-org:device-1-0" xmlns:dlna="urn:schemas-dlna-org:device-1-0">
          <specVersion><major>1</major><minor>0</minor></specVersion>
          <device>
            <deviceType>{DeviceType}</deviceType>
            <friendlyName>{Escape(server.Settings.Name)}</friendlyName>
            <manufacturer>Lyra</manufacturer>
            <manufacturerURL>https://github.com/mltsky/Lyra-Atlas</manufacturerURL>
            <modelName>Lyra media server</modelName>
            <modelNumber>1.0</modelNumber>
            <UDN>uuid:{uuid}</UDN>
            <dlna:X_DLNADOC>DMS-1.50</dlna:X_DLNADOC>
            <serviceList>
              <service>
                <serviceType>{ContentDirectory}</serviceType>
                <serviceId>urn:upnp-org:serviceId:ContentDirectory</serviceId>
                <SCPDURL>/dlna/cds.xml</SCPDURL>
                <controlURL>/dlna/control/cds</controlURL>
                <eventSubURL>/dlna/event/cds</eventSubURL>
              </service>
              <service>
                <serviceType>{ConnectionManager}</serviceType>
                <serviceId>urn:upnp-org:serviceId:ConnectionManager</serviceId>
                <SCPDURL>/dlna/cms.xml</SCPDURL>
                <controlURL>/dlna/control/cms</controlURL>
                <eventSubURL>/dlna/event/cms</eventSubURL>
              </service>
            </serviceList>
          </device>
        </root>
        """;

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text) ?? "";

    // ---------------------------------------------------------------- the actions (SOAP)

    private async Task ControlAsync(HttpContext context, bool contentDirectory, string host)
    {
        XDocument request;
        try
        {
            using StreamReader reader = new(context.Request.Body, Encoding.UTF8);
            request = XDocument.Parse(await reader.ReadToEndAsync());
        }
        catch
        {
            context.Response.StatusCode = 400;
            return;
        }
        XElement? action = request.Descendants().FirstOrDefault(e => e.Parent?.Name.LocalName == "Body");
        if (action == null) { context.Response.StatusCode = 400; return; }
        string Arg(string name) => action.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? "";
        string service = contentDirectory ? ContentDirectory : ConnectionManager;
        List<(string, string)> outputs;
        switch (action.Name.LocalName)
        {
            case "Browse":
            {
                int start = int.TryParse(Arg("StartingIndex"), out int s) ? s : 0;
                int count = int.TryParse(Arg("RequestedCount"), out int c) && c > 0 ? c : 5000;
                (string didl, int returned, int total) = Browse(Arg("ObjectID"), Arg("BrowseFlag") == "BrowseMetadata", start, count, host);
                outputs = new() { ("Result", didl), ("NumberReturned", returned.ToString()), ("TotalMatches", total.ToString()), ("UpdateID", updateId.ToString()) };
                break;
            }
            case "GetSystemUpdateID": outputs = new() { ("Id", updateId.ToString()) }; break;
            case "GetSearchCapabilities": outputs = new() { ("SearchCaps", "") }; break;
            case "GetSortCapabilities": outputs = new() { ("SortCaps", "") }; break;
            case "GetProtocolInfo":
                outputs = new() { ("Source", string.Join(',', new[] { "audio/flac", "audio/mpeg", "audio/mp4", "audio/ogg", "audio/wav", "audio/x-ms-wma", "audio/aiff", "image/jpeg" }.Select(t => $"http-get:*:{t}:*"))), ("Sink", "") };
                break;
            case "GetCurrentConnectionIDs": outputs = new() { ("ConnectionIDs", "0") }; break;
            case "GetCurrentConnectionInfo":
                outputs = new() { ("RcsID", "-1"), ("AVTransportID", "-1"), ("ProtocolInfo", ""), ("PeerConnectionManager", ""), ("PeerConnectionID", "-1"), ("Direction", "Output"), ("Status", "OK") };
                break;
            default:
                context.Response.StatusCode = 500;
                await Xml(context, Fault(401, "Invalid Action"));
                return;
        }
        await Xml(context, Envelope(action.Name.LocalName + "Response", service, outputs));
    }

    private static string Envelope(string name, string service, List<(string Name, string Value)> outputs)
    {
        StringBuilder text = new();
        using (XmlWriter x = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            x.WriteStartElement("s", "Envelope", "http://schemas.xmlsoap.org/soap/envelope/");
            x.WriteAttributeString("s", "encodingStyle", "http://schemas.xmlsoap.org/soap/envelope/", "http://schemas.xmlsoap.org/soap/encoding/");
            x.WriteStartElement("s", "Body", "http://schemas.xmlsoap.org/soap/envelope/");
            x.WriteStartElement("u", name, service);
            foreach ((string n, string v) in outputs) x.WriteElementString(n, "", v);
            x.WriteEndElement();
            x.WriteEndElement();
            x.WriteEndElement();
        }
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + text;
    }

    private static string Fault(int code, string description) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring><detail><UPnPError xmlns="urn:schemas-upnp-org:control-1-0"><errorCode>{code}</errorCode><errorDescription>{description}</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>
        """;

    // ---------------------------------------------------------------- the tree

    private sealed record Entry(string Id, string Parent, string Title, string Class, int ChildCount, Song? Song = null, Album? Album = null, string Artist = "");

    /// <summary>Browse: one object (metadata) or its children, as DIDL-Lite.</summary>
    private (string Didl, int Returned, int Total) Browse(string id, bool metadata, int start, int count, string host)
    {
        if (id.Length == 0) id = "0";
        List<Entry> found;
        if (metadata) found = Self(id) is { } self ? new List<Entry> { self } : new List<Entry>();
        else found = Children(id);
        List<Entry> page = found.Skip(start).Take(count).ToList();
        return (Didl(page, host), page.Count, found.Count);
    }

    private static string GenreId(string genre) => MusicIndex.IdOf("ge-", genre);

    private IEnumerable<IGrouping<string, Album>> Genres =>
        Music.Albums.Where(a => a.Genre.Length > 0).GroupBy(a => a.Genre, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase);

    private Entry? Self(string id)
    {
        switch (id)
        {
            case "0": return new Entry("0", "-1", server.Settings.Name, "object.container", 4);
            case "artists": return new Entry("artists", "0", "Artists", "object.container.storageFolder", Music.ArtistCount);
            case "albums": return new Entry("albums", "0", "Albums", "object.container.storageFolder", Music.AlbumCount);
            case "genres": return new Entry("genres", "0", "Genres", "object.container.storageFolder", Genres.Count());
            case "categories": return new Entry("categories", "0", "Categories", "object.container.storageFolder", Music.Folders.Count);
        }
        if (id.StartsWith("cat:"))
        {
            (int Id, string Name, string Category) f = Music.Folders.FirstOrDefault(x => "cat:" + x.Id == id);
            return f.Name == null ? null : new Entry(id, "categories", f.Name, "object.container.storageFolder", Music.Albums.Count(a => a.Category == f.Category));
        }
        if (Music.GetArtist(id) is { } artist) return ArtistEntry(artist, "artists");
        if (Music.GetAlbum(id) is { } album) return AlbumEntry(album, "albums");
        if (Music.GetSong(id) is { } song) return SongEntry(song);
        if (id.StartsWith("ge-") && Genres.FirstOrDefault(g => GenreId(g.Key) == id) is { } genre)
            return new Entry(id, "genres", genre.Key, "object.container.genre.musicGenre", genre.Count());
        return null;
    }

    private List<Entry> Children(string id)
    {
        switch (id)
        {
            case "0":
                return new List<Entry> { Self("artists")!, Self("albums")!, Self("genres")!, Self("categories")! };
            case "artists":
                return Music.Artists.Select(a => ArtistEntry(a, "artists")).ToList();
            case "albums":
                return Music.Albums.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => AlbumEntry(a, "albums")).ToList();
            case "genres":
                return Genres.Select(g => new Entry(GenreId(g.Key), "genres", g.Key, "object.container.genre.musicGenre", g.Count())).ToList();
            case "categories":
                return Music.Folders.Select(f => Self("cat:" + f.Id)!).Where(e => e != null).ToList();
        }
        if (id.StartsWith("cat:") && Self(id) is { } category)
        {
            string name = Music.Folders.First(x => "cat:" + x.Id == id).Category;
            return Music.Albums.Where(a => name.Length == 0 || a.Category == name).Select(a => AlbumEntry(a, id)).ToList();
        }
        if (id.StartsWith("ge-") && Genres.FirstOrDefault(g => GenreId(g.Key) == id) is { } genre)
            return genre.Select(a => AlbumEntry(a, id)).ToList();
        if (Music.GetArtist(id) is { } artist) return artist.Albums.Select(a => AlbumEntry(a, id)).ToList();
        if (Music.GetAlbum(id) is { } album) return album.Songs.Select(SongEntry).ToList();
        return new List<Entry>();
    }

    private static Entry ArtistEntry(Artist a, string parent) => new(a.Id, parent, a.Name, "object.container.person.musicArtist", a.Albums.Count);
    private static Entry AlbumEntry(Album a, string parent) => new(a.Id, parent, a.Name, "object.container.album.musicAlbum", a.Songs.Count, Album: a, Artist: a.Artist);
    private static Entry SongEntry(Song s) => new(s.Id, s.AlbumId, s.Title, "object.item.audioItem.musicTrack", 0, Song: s, Artist: s.Artist);

    private string Didl(List<Entry> entries, string host)
    {
        const string didl = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";
        const string dc = "http://purl.org/dc/elements/1.1/";
        const string upnp = "urn:schemas-upnp-org:metadata-1-0/upnp/";
        const string dlna = "urn:schemas-dlna-org:metadata-1-0/";
        StringBuilder text = new();
        using (XmlWriter x = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            x.WriteStartElement("DIDL-Lite", didl);
            x.WriteAttributeString("xmlns", "dc", null, dc);
            x.WriteAttributeString("xmlns", "upnp", null, upnp);
            x.WriteAttributeString("xmlns", "dlna", null, dlna);
            foreach (Entry e in entries)
            {
                bool item = e.Song != null;
                x.WriteStartElement(item ? "item" : "container", didl);
                x.WriteAttributeString("id", e.Id);
                x.WriteAttributeString("parentID", e.Parent);
                x.WriteAttributeString("restricted", "1");
                if (!item) x.WriteAttributeString("childCount", e.ChildCount.ToString());
                x.WriteElementString("title", dc, e.Title);
                x.WriteElementString("class", upnp, e.Class);
                if (e.Artist.Length > 0)
                {
                    x.WriteElementString("creator", dc, e.Artist);
                    x.WriteElementString("artist", upnp, e.Artist);
                }
                string? art = e.Album?.Id ?? e.Song?.AlbumId;
                if (art != null)
                {
                    x.WriteStartElement("albumArtURI", upnp);
                    x.WriteAttributeString("dlna", "profileID", dlna, "JPEG_LRG");
                    x.WriteString($"http://{host}/dlna/art/{art}.jpg");
                    x.WriteEndElement();
                }
                if (e.Album is { } album)
                {
                    if (album.Year > 0) x.WriteElementString("date", dc, $"{album.Year}-01-01");
                    if (album.Genre.Length > 0) x.WriteElementString("genre", upnp, album.Genre);
                }
                if (e.Song is { } s)
                {
                    Details? d = Music.DetailsOf(s);
                    x.WriteElementString("album", upnp, s.Album);
                    if (s.Track > 0) x.WriteElementString("originalTrackNumber", upnp, s.Track.ToString());
                    if (s.Genre.Length > 0) x.WriteElementString("genre", upnp, s.Genre);
                    if (s.Year > 0) x.WriteElementString("date", dc, $"{s.Year}-01-01");
                    string type = MediaFiles.ContentType(s.Suffix);
                    x.WriteStartElement("res", didl);
                    x.WriteAttributeString("protocolInfo", $"http-get:*:{type}:DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000");
                    if (d != null)
                    {
                        x.WriteAttributeString("size", d.Size.ToString());
                        if (d.Seconds > 0) x.WriteAttributeString("duration", TimeSpan.FromSeconds(d.Seconds).ToString(@"h\:mm\:ss") + ".000");
                        if (d.BitRate > 0) x.WriteAttributeString("bitrate", (d.BitRate * 1000 / 8).ToString());
                        if (d.SampleRate > 0) x.WriteAttributeString("sampleFrequency", d.SampleRate.ToString());
                        if (d.BitDepth > 0) x.WriteAttributeString("bitsPerSample", d.BitDepth.ToString());
                    }
                    x.WriteString($"http://{host}/dlna/media/{s.Id}.{s.Suffix}");
                    x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteEndElement();
        }
        return text.ToString();
    }

    // ---------------------------------------------------------------- the services' descriptions

    private const string ScpdContentDirectory = """
        <?xml version="1.0" encoding="utf-8"?>
        <scpd xmlns="urn:schemas-upnp-org:service-1-0">
          <specVersion><major>1</major><minor>0</minor></specVersion>
          <actionList>
            <action><name>Browse</name><argumentList>
              <argument><name>ObjectID</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_ObjectID</relatedStateVariable></argument>
              <argument><name>BrowseFlag</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_BrowseFlag</relatedStateVariable></argument>
              <argument><name>Filter</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_Filter</relatedStateVariable></argument>
              <argument><name>StartingIndex</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_Index</relatedStateVariable></argument>
              <argument><name>RequestedCount</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>
              <argument><name>SortCriteria</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_SortCriteria</relatedStateVariable></argument>
              <argument><name>Result</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_Result</relatedStateVariable></argument>
              <argument><name>NumberReturned</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>
              <argument><name>TotalMatches</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>
              <argument><name>UpdateID</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_UpdateID</relatedStateVariable></argument>
            </argumentList></action>
            <action><name>GetSearchCapabilities</name><argumentList><argument><name>SearchCaps</name><direction>out</direction><relatedStateVariable>SearchCapabilities</relatedStateVariable></argument></argumentList></action>
            <action><name>GetSortCapabilities</name><argumentList><argument><name>SortCaps</name><direction>out</direction><relatedStateVariable>SortCapabilities</relatedStateVariable></argument></argumentList></action>
            <action><name>GetSystemUpdateID</name><argumentList><argument><name>Id</name><direction>out</direction><relatedStateVariable>SystemUpdateID</relatedStateVariable></argument></argumentList></action>
          </actionList>
          <serviceStateTable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_ObjectID</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_BrowseFlag</name><dataType>string</dataType><allowedValueList><allowedValue>BrowseMetadata</allowedValue><allowedValue>BrowseDirectChildren</allowedValue></allowedValueList></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_Filter</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_Index</name><dataType>ui4</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_Count</name><dataType>ui4</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_SortCriteria</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_Result</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_UpdateID</name><dataType>ui4</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>SearchCapabilities</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>SortCapabilities</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="yes"><name>SystemUpdateID</name><dataType>ui4</dataType></stateVariable>
          </serviceStateTable>
        </scpd>
        """;

    private const string ScpdConnectionManager = """
        <?xml version="1.0" encoding="utf-8"?>
        <scpd xmlns="urn:schemas-upnp-org:service-1-0">
          <specVersion><major>1</major><minor>0</minor></specVersion>
          <actionList>
            <action><name>GetProtocolInfo</name><argumentList>
              <argument><name>Source</name><direction>out</direction><relatedStateVariable>SourceProtocolInfo</relatedStateVariable></argument>
              <argument><name>Sink</name><direction>out</direction><relatedStateVariable>SinkProtocolInfo</relatedStateVariable></argument>
            </argumentList></action>
            <action><name>GetCurrentConnectionIDs</name><argumentList>
              <argument><name>ConnectionIDs</name><direction>out</direction><relatedStateVariable>CurrentConnectionIDs</relatedStateVariable></argument>
            </argumentList></action>
            <action><name>GetCurrentConnectionInfo</name><argumentList>
              <argument><name>ConnectionID</name><direction>in</direction><relatedStateVariable>A_ARG_TYPE_ConnectionID</relatedStateVariable></argument>
              <argument><name>RcsID</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_RcsID</relatedStateVariable></argument>
              <argument><name>AVTransportID</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_AVTransportID</relatedStateVariable></argument>
              <argument><name>ProtocolInfo</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_ProtocolInfo</relatedStateVariable></argument>
              <argument><name>PeerConnectionManager</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_ConnectionManager</relatedStateVariable></argument>
              <argument><name>PeerConnectionID</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_ConnectionID</relatedStateVariable></argument>
              <argument><name>Direction</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_Direction</relatedStateVariable></argument>
              <argument><name>Status</name><direction>out</direction><relatedStateVariable>A_ARG_TYPE_ConnectionStatus</relatedStateVariable></argument>
            </argumentList></action>
          </actionList>
          <serviceStateTable>
            <stateVariable sendEvents="yes"><name>SourceProtocolInfo</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="yes"><name>SinkProtocolInfo</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="yes"><name>CurrentConnectionIDs</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_ConnectionStatus</name><dataType>string</dataType><allowedValueList><allowedValue>OK</allowedValue><allowedValue>ContentFormatMismatch</allowedValue><allowedValue>InsufficientBandwidth</allowedValue><allowedValue>UnreliableChannel</allowedValue><allowedValue>Unknown</allowedValue></allowedValueList></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_ConnectionManager</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_Direction</name><dataType>string</dataType><allowedValueList><allowedValue>Input</allowedValue><allowedValue>Output</allowedValue></allowedValueList></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_ProtocolInfo</name><dataType>string</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_ConnectionID</name><dataType>i4</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_AVTransportID</name><dataType>i4</dataType></stateVariable>
            <stateVariable sendEvents="no"><name>A_ARG_TYPE_RcsID</name><dataType>i4</dataType></stateVariable>
          </serviceStateTable>
        </scpd>
        """;

    /// <summary>The library changed: renderers that look at the update id read it again.</summary>
    public void LibraryChanged() => Interlocked.Increment(ref updateId);
}
