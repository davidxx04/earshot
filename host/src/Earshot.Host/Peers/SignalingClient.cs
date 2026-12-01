using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Earshot.Core.Tunnel;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Peers;

/// <summary>
/// The connection of this PC to its room in the introduction server. It is open all the time Earshot runs, so a phone can find
/// the PC at any moment, and it opens again by itself when it drops. Only a few small messages go through it.
/// </summary>
internal sealed class SignalingClient(Uri server, HostIdentity identity, ILogger logger) : IAsyncDisposable
{
    private const int MaxMessageBytes = 64 * 1024;
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private ClientWebSocket? _socket;
    private Task? _loop;
    private bool _warned;

    /// <summary>A message from a phone. Raised on the thread that reads the socket, one at a time.</summary>
    public event Action<JsonObject>? Message;

    public bool Connected => _socket?.State == WebSocketState.Open;

    public void Start() => _loop = Task.Run(() => RunAsync(_stop.Token));

    public async Task SendAsync(JsonObject message)
    {
        if (_socket is not { State: WebSocketState.Open } socket)
        {
            return;
        }
        var data = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _sending.WaitAsync();
        try
        {
            await socket.SendAsync(data, WebSocketMessageType.Text, true, _stop.Token);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The loop notices and connects again.
        }
        finally
        {
            _sending.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_loop is not null)
        {
            await _loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task RunAsync(CancellationToken stop)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.Zero;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    timeout.CancelAfter(ConnectTimeout);
                    await socket.ConnectAsync(RoomAddress(), timeout.Token);
                }
                _socket = socket;
                delay = TimeSpan.FromSeconds(1);
                _warned = false;
                logger.LogInformation("Connected to the introduction server, room {Room}", identity.Room);
                using var keepAlive = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var pinging = PingAsync(socket, keepAlive.Token);
                await ReceiveAsync(socket, stop);
                await keepAlive.CancelAsync();
                await pinging.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                logger.LogInformation("The introduction server closed the connection");
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException or IOException)
            {
                if (stop.IsCancellationRequested)
                {
                    return;
                }
                if (!_warned)
                {
                    logger.LogWarning("The introduction server cannot be reached: {Error}", e.Message);
                    _warned = true;
                }
            }
            finally
            {
                _socket = null;
            }
            try
            {
                await Task.Delay(delay, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
        }
    }

    /// <summary>wss://server/signal/room?role=host, with the proof that this PC owns the key of the room.</summary>
    private Uri RoomAddress()
    {
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var scheme = server.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        var query = $"role=host&key={HostIdentity.Base64Url(identity.PublicKey)}&time={time}&sig={identity.Sign($"{identity.Room}:{time}")}";
        return new Uri($"{scheme}://{server.Authority}/signal/{identity.Room}?{query}");
    }

    private async Task PingAsync(ClientWebSocket socket, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(KeepAlive, stop);
            await _sending.WaitAsync(stop);
            try
            {
                await socket.SendAsync("ping"u8.ToArray(), WebSocketMessageType.Text, true, stop);
            }
            finally
            {
                _sending.Release();
            }
        }
    }

    private async Task ReceiveAsync(ClientWebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[MaxMessageBytes];
        while (socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    throw new WebSocketException("Message too big");
                }
                result = await socket.ReceiveAsync(buffer.AsMemory(length), stop);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                length += result.Count;
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text || buffer.AsSpan(0, length).SequenceEqual("pong"u8))
            {
                continue;
            }
            try
            {
                if (JsonNode.Parse(buffer.AsSpan(0, length)) is JsonObject message)
                {
                    Message?.Invoke(message);
                }
            }
            catch (JsonException)
            {
                // Not for us.
            }
        }
    }
}
