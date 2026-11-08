using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>Cliente WebSocket do plugin "HTPC Bridge" do MusicBee, com reconexão automática.</summary>
public sealed class BridgeClient : IDisposable
{
    private readonly AppConfig config;
    private readonly SemaphoreSlim sendLock = new(1, 1);
    private CancellationTokenSource? cts;
    private ClientWebSocket? socket;
    private bool wasConnected;

    /// <summary>Disparado em thread de fundo; quem escuta deve levar o trabalho para a thread de UI.</summary>
    public event Action<JsonElement>? MessageReceived;
    public event Action<bool>? ConnectionChanged;

    public bool IsConnected => socket?.State == WebSocketState.Open;

    /// <summary>
    /// Conexão de baixa latência. O servidor (HttpListener dentro do MusicBee) envia várias mensagens pequenas em
    /// sequência; com o algoritmo de Nagle e o ACK atrasado do Windows a segunda podia ficar até ~200 ms parada.
    /// Aqui desligamos o Nagle e pedimos ao Windows que confirme cada segmento na hora (SIO_TCP_SET_ACK_FREQUENCY = 1).
    /// </summary>
    private static readonly HttpMessageInvoker LowLatencyInvoker = new(new SocketsHttpHandler
    {
        ConnectCallback = async (context, cancellationToken) =>
        {
            Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                socket.IOControl((IOControlCode)0x98000017, BitConverter.GetBytes(1), null);
            }
            catch
            {
                // sem suporte neste Windows: segue só com NoDelay
            }

            try
            {
                await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    });

    public BridgeClient(AppConfig config)
    {
        this.config = config;
    }

    public void Start()
    {
        cts = new CancellationTokenSource();
        CancellationToken ct = cts.Token;
        _ = Task.Run(() => RunAsync(ct));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                config.TryApplyBridgeFile(); // pega token/porta novos gravados pelo plugin
                using ClientWebSocket ws = new();
                socket = ws;
                Uri uri = new($"ws://{config.Host}:{config.Port}/?token={Uri.EscapeDataString(config.Token)}");
                await ws.ConnectAsync(uri, LowLatencyInvoker, ct).ConfigureAwait(false);
                SetConnected(true);
                await ReceiveLoop(ws, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // servidor fora do ar ou token inválido: tenta de novo depois
            }
            finally
            {
                socket = null;
                SetConnected(false);
            }

            try { await Task.Delay(2000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream ms = new();

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) return;

                ms.Write(buffer, 0, result.Count);
                if (ms.Length > 64 * 1024 * 1024) return;
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text) continue;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(ms.GetBuffer().AsMemory(0, (int)ms.Length));
                MessageReceived?.Invoke(doc.RootElement.Clone());
            }
            catch (JsonException)
            {
                // mensagem inválida: ignora
            }
        }
    }

    private void SetConnected(bool value)
    {
        if (wasConnected == value) return;
        wasConnected = value;
        ConnectionChanged?.Invoke(value);
    }

    public async Task<bool> SendAsync(object payload)
    {
        ClientWebSocket? ws = socket;
        if (ws == null || ws.State != WebSocketState.Open) return false;

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        await sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            sendLock.Release();
        }
    }

    public void Send(object payload)
    {
        _ = SendAsync(payload);
    }

    public void Dispose()
    {
        try { cts?.Cancel(); } catch { }
        try { socket?.Abort(); } catch { }
    }
}
