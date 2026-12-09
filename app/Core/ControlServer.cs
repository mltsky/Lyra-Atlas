using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>An answer of the control API: status, content type and body.</summary>
public sealed record ApiReply(int Status, string ContentType, byte[] Body)
{
    /// <summary>A file sent as it is read from disk (any size; a Range header gets only that part), in place of Body.</summary>
    public string? FilePath { get; init; }

    public static ApiReply File(string path, string contentType) => new(200, contentType, Array.Empty<byte>()) { FilePath = path };

    public static ApiReply Json(string json, int status = 200) => new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

    public static ApiReply Error(int status, string message) =>
        Json(JsonSerializer.Serialize(new { ok = false, error = message }), status);
}

/// <summary>How a ControlServer listens: where, who may use it, how big a request can be.</summary>
public sealed class ControlServerOptions
{
    /// <summary>The address it listens on: 127.0.0.1 (this computer only, the default) or Any (the home network too).</summary>
    public IPAddress Bind { get; init; } = IPAddress.Loopback;

    /// <summary>When set, decides each request's token in place of the single token (true: allowed).</summary>
    public Func<string, bool>? Authorize { get; init; }

    /// <summary>Paths anyone may ask for without a token (pairing, hello).</summary>
    public IReadOnlySet<string> OpenPaths { get; init; } = new HashSet<string>();

    public int MaxBody { get; init; } = 64 * 1024;

    /// <summary>Its name in the log.</summary>
    public string Name { get; init; } = "API de controle";
}

/// <summary>
/// A small HTTP server on this computer only (127.0.0.1) so other apps — a Game Bar widget, a Stream Deck button, a script —
/// can read what is playing (with volume and favorite) and control the player. Plain HTTP (GET or POST, parameters in the
/// query string, a form or a JSON body) plus a Server-Sent Events stream (/api/events) that pushes the state as it changes.
/// Nothing outside this computer can reach it.
/// </summary>
public sealed class ControlServer : IDisposable
{
    private const int MaxHeader = 16 * 1024;

    private readonly int port;
    private readonly string token;
    private readonly ControlServerOptions options;
    private readonly Func<string, string, Dictionary<string, string>, Task<ApiReply>> handler;
    private readonly CancellationTokenSource cts = new();
    private readonly List<(Stream Stream, SemaphoreSlim Gate)> listeners = new();
    private TcpListener? listener;

    /// <param name="handler">(method, path, parameters) → reply. Called on a background thread.</param>
    public ControlServer(int port, string token, Func<string, string, Dictionary<string, string>, Task<ApiReply>> handler,
        ControlServerOptions? options = null)
    {
        this.port = port;
        this.token = token ?? "";
        this.handler = handler;
        this.options = options ?? new ControlServerOptions();
    }

    public int Port => port;

    /// <summary>Someone is listening to /api/events.</summary>
    public bool HasListeners
    {
        get { lock (listeners) return listeners.Count > 0; }
    }

    public bool Start()
    {
        try
        {
            listener = new TcpListener(options.Bind, port);
            listener.Start();
            _ = AcceptLoop();
            CrashLog.Mark(options.Name + ": http://" + (Equals(options.Bind, IPAddress.Loopback) ? "127.0.0.1" : options.Bind.ToString()) + ":" + port + "/api");
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write(options.Name + " (porta " + port + ")", ex);
            listener = null;
            return false;
        }
    }

    private async Task AcceptLoop()
    {
        while (!cts.IsCancellationRequested && listener != null)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
            }
            catch
            {
                if (cts.IsCancellationRequested) return;
                await Task.Delay(200).ConfigureAwait(false);
                continue;
            }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        bool keepOpen = false;
        try
        {
            client.NoDelay = true;
            NetworkStream stream = client.GetStream();
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            // ---- request line and headers
            byte[] buffer = new byte[MaxHeader];
            int length = 0, headerEnd = -1;
            while (headerEnd < 0)
            {
                if (length >= buffer.Length) { await Write(stream, ApiReply.Error(431, "header_too_large")); return; }
                int n = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token).ConfigureAwait(false);
                if (n == 0) return;
                length += n;
                headerEnd = IndexOf(buffer, length, "\r\n\r\n"u8);
            }
            string head = Encoding.ASCII.GetString(buffer, 0, headerEnd);
            string[] lines = head.Split("\r\n");
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) { await Write(stream, ApiReply.Error(400, "bad_request")); return; }
            string method = first[0].ToUpperInvariant();
            string target = first[1];
            Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }

            // ---- body
            byte[] body = Array.Empty<byte>();
            if (headers.TryGetValue("Content-Length", out string? cl) && int.TryParse(cl, out int contentLength) && contentLength > 0)
            {
                if (contentLength > options.MaxBody) { await Write(stream, ApiReply.Error(413, "body_too_large")); return; }
                body = new byte[contentLength];
                int have = Math.Min(contentLength, length - headerEnd - 4);
                Array.Copy(buffer, headerEnd + 4, body, 0, have);
                while (have < contentLength)
                {
                    int n = await stream.ReadAsync(body.AsMemory(have), timeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    have += n;
                }
            }

            if (method == "OPTIONS")
            {
                await Write(stream, new ApiReply(204, "text/plain", Array.Empty<byte>())).ConfigureAwait(false);
                return;
            }

            // ---- path and parameters (query string, then the body: JSON object or form)
            int q = target.IndexOf('?');
            string path = Uri.UnescapeDataString(q >= 0 ? target[..q] : target).TrimEnd('/').ToLowerInvariant();
            Dictionary<string, string> parameters = new(StringComparer.OrdinalIgnoreCase);
            if (q >= 0) ParseForm(target[(q + 1)..], parameters);
            if (body.Length > 0) ParseBody(body, headers.TryGetValue("Content-Type", out string? ct) ? ct : "", parameters);

            // who asks (set here, so a request can't claim another address)
            parameters["_peer"] = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
            string given = headers.TryGetValue("X-Api-Token", out string? h) ? h : parameters.TryGetValue("token", out string? t) ? t : "";
            if (options.Authorize != null)
            {
                if (!options.OpenPaths.Contains(path) && !options.Authorize(given)) { await Write(stream, ApiReply.Error(401, "not_paired")); return; }
            }
            else if (token.Length > 0 && given != token) { await Write(stream, ApiReply.Error(401, "token_required")); return; }

            if (path == "/api/events")
            {
                keepOpen = true;
                await ServeEvents(client, stream).ConfigureAwait(false);
                return;
            }

            ApiReply reply;
            try
            {
                reply = await handler(method, path, parameters).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                CrashLog.Mark("API de controle: " + path + ": " + ex.Message);
                reply = ApiReply.Error(500, ex.Message);
            }
            if (reply.FilePath != null)
                await WriteFile(stream, reply, headers.TryGetValue("Range", out string? range) ? range : "", method == "HEAD", cts.Token).ConfigureAwait(false);
            else
            {
                bool gzip = headers.TryGetValue("Accept-Encoding", out string? encodings) && encodings.Contains("gzip", StringComparison.OrdinalIgnoreCase);
                await Write(stream, reply, gzip).ConfigureAwait(false);
            }
        }
        catch
        {
            // the other side went away
        }
        finally
        {
            if (!keepOpen)
            {
                try { client.Close(); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>Server-Sent Events: the state now, then every change, until the other side closes.</summary>
    private async Task ServeEvents(TcpClient client, NetworkStream stream)
    {
        string headers = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-store\r\n"
                         + Cors() + "Connection: keep-alive\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), cts.Token).ConfigureAwait(false);
        SemaphoreSlim gate = new(1, 1);
        lock (listeners) listeners.Add((stream, gate));
        try
        {
            ApiReply now = await handler("GET", "/api/state", new Dictionary<string, string>()).ConfigureAwait(false);
            await Send(stream, gate, "state", Encoding.UTF8.GetString(now.Body)).ConfigureAwait(false);
            byte[] sink = new byte[256];
            while (!cts.IsCancellationRequested)
            {
                int n = await stream.ReadAsync(sink, cts.Token).ConfigureAwait(false);
                if (n == 0) break;   // closed
            }
        }
        catch
        {
            // closed
        }
        finally
        {
            lock (listeners) listeners.RemoveAll(l => ReferenceEquals(l.Stream, stream));
            try { client.Close(); } catch { /* ignore */ }
        }
    }

    /// <summary>Sends an event to everyone listening to /api/events.</summary>
    public void Broadcast(string eventName, string json)
    {
        List<(Stream Stream, SemaphoreSlim Gate)> now;
        lock (listeners) now = listeners.ToList();
        foreach ((Stream stream, SemaphoreSlim gate) in now) _ = Send(stream, gate, eventName, json);
    }

    private async Task Send(Stream stream, SemaphoreSlim gate, string eventName, string json)
    {
        byte[] data = Encoding.UTF8.GetBytes("event: " + eventName + "\ndata: " + json + "\n\n");
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(data, cts.Token).ConfigureAwait(false);
            await stream.FlushAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            lock (listeners) listeners.RemoveAll(l => ReferenceEquals(l.Stream, stream));
            try { stream.Dispose(); } catch { /* ignore */ }
        }
        finally
        {
            gate.Release();
        }
    }

    private static string Cors() =>
        "Access-Control-Allow-Origin: *\r\nAccess-Control-Allow-Headers: *\r\nAccess-Control-Allow-Methods: GET, HEAD, POST, OPTIONS\r\n"
        + "Access-Control-Allow-Private-Network: true\r\n";

    private static async Task Write(Stream stream, ApiReply reply, bool gzip = false)
    {
        // big text answers (the library's songs, for the phone) go compressed when the other side takes it: ten times smaller
        byte[] body = reply.Body;
        string encoding = "";
        if (gzip && body.Length > 4096 && (reply.ContentType.StartsWith("application/json", StringComparison.Ordinal) || reply.ContentType.StartsWith("text/", StringComparison.Ordinal)))
        {
            using MemoryStream packed = new();
            using (System.IO.Compression.GZipStream zip = new(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) zip.Write(body, 0, body.Length);
            body = packed.ToArray();
            encoding = "Content-Encoding: gzip\r\n";
        }
        string reason = reply.Status switch
        {
            200 => "OK", 204 => "No Content", 206 => "Partial Content", 403 => "Forbidden", 416 => "Range Not Satisfiable", 503 => "Service Unavailable", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found",
            409 => "Conflict", 413 => "Payload Too Large", 431 => "Request Header Fields Too Large", _ => "Error",
        };
        string head = $"HTTP/1.1 {reply.Status} {reason}\r\nContent-Type: {reply.ContentType}\r\nContent-Length: {body.Length}\r\n" + encoding
                      + "Cache-Control: no-store\r\n" + Cors() + "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head)).ConfigureAwait(false);
        if (body.Length > 0) await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// A file from disk, streamed: the whole file, or the part a "Range: bytes=a-b" header asks for (so a download that was cut
    /// off goes on from where it stopped).
    /// </summary>
    private static async Task WriteFile(Stream stream, ApiReply reply, string range, bool headOnly, CancellationToken cancel)
    {
        FileStream file;
        try
        {
            file = new FileStream(reply.FilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);
        }
        catch
        {
            await Write(stream, ApiReply.Error(404, "no_such_file")).ConfigureAwait(false);
            return;
        }
        await using (file)
        {
            long size = file.Length, start = 0, end = size - 1;
            bool partial = false;
            if (range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) && !range.Contains(','))
            {
                string[] parts = range[6..].Split('-');
                bool hasA = long.TryParse(parts[0].Trim(), out long a);
                bool hasB = parts.Length > 1 && long.TryParse(parts[1].Trim(), out long b) && (end = b) >= 0;
                if (hasA)
                {
                    start = a;
                    end = hasB ? Math.Min(end, size - 1) : size - 1;
                }
                else if (hasB)
                {
                    start = Math.Max(0, size - end);   // "bytes=-500": the last 500
                    end = size - 1;
                }
                if (start >= size || start > end)
                {
                    string bad = $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{size}\r\nContent-Length: 0\r\n" + Cors() + "Connection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(bad), cancel).ConfigureAwait(false);
                    return;
                }
                partial = true;
            }
            long length = end - start + 1;
            string head = (partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n")
                          + $"Content-Type: {reply.ContentType}\r\nContent-Length: {length}\r\nAccept-Ranges: bytes\r\n"
                          + (partial ? $"Content-Range: bytes {start}-{end}/{size}\r\n" : "")
                          + "Cache-Control: no-store\r\n" + Cors() + "Connection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancel).ConfigureAwait(false);
            if (headOnly || length <= 0) { await stream.FlushAsync(cancel).ConfigureAwait(false); return; }
            file.Seek(start, SeekOrigin.Begin);
            byte[] buffer = new byte[1 << 16];
            long left = length;
            while (left > 0)
            {
                int n = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), cancel).ConfigureAwait(false);
                if (n <= 0) break;
                await stream.WriteAsync(buffer.AsMemory(0, n), cancel).ConfigureAwait(false);
                left -= n;
            }
            await stream.FlushAsync(cancel).ConfigureAwait(false);
        }
    }

    private static int IndexOf(byte[] buffer, int length, ReadOnlySpan<byte> pattern) =>
        buffer.AsSpan(0, length).IndexOf(pattern);

    private static void ParseForm(string text, Dictionary<string, string> into)
    {
        foreach (string pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            string key = Decode(eq >= 0 ? pair[..eq] : pair);
            string value = eq >= 0 ? Decode(pair[(eq + 1)..]) : "";
            if (key.Length > 0) into[key] = value;
        }
    }

    private static string Decode(string s)
    {
        try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
        catch { return s; }
    }

    private static void ParseBody(byte[] body, string contentType, Dictionary<string, string> into)
    {
        string text = Encoding.UTF8.GetString(body).Trim();
        if (text.StartsWith('{'))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(text);
                foreach (JsonProperty p in doc.RootElement.EnumerateObject())
                {
                    into[p.Name] = p.Value.ValueKind switch
                    {
                        JsonValueKind.String => p.Value.GetString() ?? "",
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        JsonValueKind.Null => "",
                        _ => p.Value.GetRawText(),
                    };
                }
            }
            catch { /* not JSON after all */ }
            return;
        }
        if (contentType.Contains("form", StringComparison.OrdinalIgnoreCase) || text.Contains('=')) ParseForm(text, into);
    }

    public void Dispose()
    {
        cts.Cancel();
        try { listener?.Stop(); } catch { /* ignore */ }
        lock (listeners)
        {
            foreach ((Stream stream, SemaphoreSlim _) in listeners)
            {
                try { stream.Dispose(); } catch { /* ignore */ }
            }
            listeners.Clear();
        }
    }
}
