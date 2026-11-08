using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MusicBeePlugin
{
    /// <summary>Um cliente conectado por WebSocket. O envio é serializado por um semáforo.</summary>
    public sealed class ClientConnection
    {
        private readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);

        public Guid Id { get; } = Guid.NewGuid();
        public WebSocket Socket { get; }

        public ClientConnection(WebSocket socket)
        {
            Socket = socket;
        }

        public async Task SendAsync(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Socket.State == WebSocketState.Open)
                {
                    await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                // cliente desconectou no meio do envio; o loop de recebimento faz a limpeza
            }
            finally
            {
                sendLock.Release();
            }
        }
    }

    /// <summary>
    /// Servidor WebSocket local (somente 127.0.0.1/localhost) baseado em HttpListener.
    /// Só aceita conexões com ?token=... correto, para que um site aberto no navegador
    /// não consiga controlar o MusicBee.
    /// </summary>
    public sealed class BridgeServer
    {
        private const int MaxMessageBytes = 32 * 1024 * 1024; // espaço para capas enviadas pelo app

        private readonly int port;
        private readonly string token;
        private readonly Action<ClientConnection, string> onMessage;
        private readonly Action<ClientConnection> onConnected;
        private readonly Action<string> log;
        private readonly ConcurrentDictionary<Guid, ClientConnection> clients = new ConcurrentDictionary<Guid, ClientConnection>();

        private HttpListener listener;
        private CancellationTokenSource cts;

        public int ClientCount
        {
            get { return clients.Count; }
        }

        public BridgeServer(int port, string token,
            Action<ClientConnection, string> onMessage,
            Action<ClientConnection> onConnected,
            Action<string> log)
        {
            this.port = port;
            this.token = token;
            this.onMessage = onMessage;
            this.onConnected = onConnected;
            this.log = log;
        }

        public void Start()
        {
            cts = new CancellationTokenSource();
            listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Prefixes.Add("http://localhost:" + port + "/");
            listener.Start();

            CancellationToken ct = cts.Token;
            Task.Run(() => AcceptLoop(ct));
        }

        public void Stop()
        {
            try { if (cts != null) cts.Cancel(); } catch { }
            try { if (listener != null) listener.Close(); } catch { }
            foreach (ClientConnection c in clients.Values)
            {
                try { c.Socket.Abort(); } catch { }
            }
            clients.Clear();
        }

        public void Broadcast(string text)
        {
            foreach (ClientConnection c in clients.Values)
            {
                c.SendAsync(text);
            }
        }

        private async Task AcceptLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch
                {
                    break; // listener fechado
                }

                Task.Run(() => HandleContext(ctx, ct));
            }
        }

        private async Task HandleContext(HttpListenerContext ctx, CancellationToken ct)
        {
            ClientConnection client = null;
            try
            {
                if (!ctx.Request.IsWebSocketRequest)
                {
                    byte[] body = Encoding.UTF8.GetBytes("HTPC Bridge está ativo. Conecte via WebSocket.");
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    ctx.Response.OutputStream.Write(body, 0, body.Length);
                    ctx.Response.Close();
                    return;
                }

                if (ctx.Request.QueryString["token"] != token)
                {
                    ctx.Response.StatusCode = 401;
                    ctx.Response.Close();
                    return;
                }

                HttpListenerWebSocketContext wsContext;
                try
                {
                    wsContext = await ctx.AcceptWebSocketAsync(null).ConfigureAwait(false);
                }
                catch
                {
                    ctx.Response.StatusCode = 500;
                    ctx.Response.Close();
                    return;
                }

                client = new ClientConnection(wsContext.WebSocket);
                clients[client.Id] = client;
                log("Cliente conectado (" + clients.Count + " no total)");

                try { onConnected(client); } catch (Exception ex) { log("onConnected: " + ex.Message); }

                await ReceiveLoop(client, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log("Erro na conexão: " + ex.Message);
            }
            finally
            {
                if (client != null)
                {
                    ClientConnection removed;
                    clients.TryRemove(client.Id, out removed);
                    try { client.Socket.Dispose(); } catch { }
                    log("Cliente desconectado (" + clients.Count + " restantes)");
                }
            }
        }

        private async Task ReceiveLoop(ClientConnection client, CancellationToken ct)
        {
            byte[] buffer = new byte[16 * 1024];
            using (MemoryStream ms = new MemoryStream())
            {
                while (client.Socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await client.Socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            try
                            {
                                await client.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None)
                                    .ConfigureAwait(false);
                            }
                            catch { }
                            return;
                        }

                        ms.Write(buffer, 0, result.Count);

                        if (ms.Length > MaxMessageBytes)
                        {
                            try
                            {
                                await client.Socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "too big", CancellationToken.None)
                                    .ConfigureAwait(false);
                            }
                            catch { }
                            return;
                        }
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string text = Encoding.UTF8.GetString(ms.ToArray());
                        try { onMessage(client, text); } catch (Exception ex) { log("onMessage: " + ex.Message); }
                    }
                }
            }
        }
    }
}
