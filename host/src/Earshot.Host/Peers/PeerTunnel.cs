using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataChannelDotnet;
using DataChannelDotnet.Bindings;
using DataChannelDotnet.Data;
using DataChannelDotnet.Impl;
using Earshot.Core.Tunnel;
using Earshot.Host.Web;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Peers;

/// <summary>
/// One phone connected over WebRTC. The phone opens data channels, and each one becomes what the app used before over the
/// network, now made on this PC against the public server on loopback, with the cookie of the phone:
/// <list type="bullet">
/// <item><c>rpc</c>: requests and responses (orders, covers, pairing), and a ping every two seconds in both directions.</item>
/// <item><c>ws /path</c>: a WebSocket (the state of the player, the remote view).</item>
/// <item><c>get /path</c>: a response that never ends (the audio).</item>
/// </list>
/// So the server, its checks and everything behind it stay as they were.
/// </summary>
internal sealed class PeerTunnel : IAsyncDisposable
{
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private const int ChunkBytes = 32 * 1024;

    /// <summary>More than this waiting to be sent means that the network cannot keep up with the audio: start again.</summary>
    private const long MaxStreamBacklog = 1024 * 1024;

    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly RtcPeerConnection _connection;
    private readonly HttpClient _http;
    private readonly Uri _local;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _closing = new();
    private readonly List<TunnelChannel> _channels = [];
    private readonly Lock _lock = new();
    private long _lastHeard = Environment.TickCount64;
    private string? _device;
    private int _disposed;

    private readonly SignalSwitch _signal;

    public PeerTunnel(string peer, RtcPeerConfiguration configuration, HttpClient http, int publicPort, SignalSwitch signal, ILogger logger)
    {
        Peer = peer;
        _signal = signal;
        _http = http;
        _local = new Uri($"http://127.0.0.1:{publicPort}");
        _logger = logger;
        _connection = new RtcPeerConnection(configuration);
        _connection.OnDataChannel += (_, channel) => Attach(channel);
        _connection.OnConnectionStateChange += (_, state) => OnState(state);
        _ = WatchAsync(_closing.Token);
    }

    public string Peer { get; }

    public RtcPeerConnection Connection => _connection;

    /// <summary>Raised once, when the phone is gone or the connection is closed.</summary>
    public event Action<PeerTunnel>? Closed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        await _closing.CancelAsync();
        TunnelChannel[] channels;
        lock (_lock)
        {
            channels = [.. _channels];
        }
        foreach (var channel in channels)
        {
            channel.Close();
        }
        try
        {
            _connection.Dispose();
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Closing a peer connection");
        }
        Closed?.Invoke(this);
    }

    private void OnState(rtcState state)
    {
        switch (state)
        {
            case rtcState.RTC_CONNECTED:
                var kind = _connection.TryGetSelectedCandidatePair(out var pair) ? Describe(pair) : "unknown";
                _logger.LogInformation("Phone {Peer} connected ({Kind})", Peer, kind);
                break;
            case rtcState.RTC_FAILED or rtcState.RTC_CLOSED:
                _logger.LogInformation("Phone {Peer} disconnected ({State})", Peer, state);
                _ = DisposeAsync().AsTask();
                break;
        }
    }

    /// <summary>"direct" or "relay", from the selected pair of candidates (a=candidate lines).</summary>
    private static string Describe(RtcCandidatePair pair) =>
        (pair.LocalCandidate ?? "").Contains("typ relay") || (pair.RemoteCandidate ?? "").Contains("typ relay") ? "relay" : "direct";

    /// <summary>Closes the connection when the phone has said nothing for a while: a phone that loses the signal closes nothing.</summary>
    private async Task WatchAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(PingInterval, stop);
                if (Environment.TickCount64 - Interlocked.Read(ref _lastHeard) > Silence.TotalMilliseconds)
                {
                    _logger.LogInformation("Phone {Peer} went silent", Peer);
                    await DisposeAsync();
                    return;
                }
                foreach (var channel in Channels("rpc"))
                {
                    channel.Send(Envelope.Encode(JsonSerializer.SerializeToUtf8Bytes(new RpcHeader { Method = "PING" }, Json), []), text: false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
    }

    private List<TunnelChannel> Channels(string label)
    {
        lock (_lock)
        {
            return _channels.Where(c => c.Label == label && c.IsOpen).ToList();
        }
    }

    private void Attach(IRtcDataChannel raw)
    {
        var channel = new TunnelChannel(raw, _signal);
        lock (_lock)
        {
            _channels.Add(channel);
        }
        _ = channel.Closed.ContinueWith(_ =>
        {
            lock (_lock)
            {
                _channels.Remove(channel);
            }
            _logger.LogInformation("Channel {Label} of {Peer} closed", channel.Label, Peer);
        }, TaskScheduler.Default);

        var label = channel.Label;
        Task work = label switch
        {
            "rpc" => Task.Run(() => RunRpcAsync(channel)),
            _ when label.StartsWith("ws /api/", StringComparison.Ordinal) => Task.Run(() => RunSocketAsync(channel, label[3..])),
            _ when label.StartsWith("get /api/", StringComparison.Ordinal) => Task.Run(() => RunStreamAsync(channel, label[4..])),
            _ => Task.Run(channel.Close),
        };
        _ = work.ContinueWith(t => _logger.LogWarning(t.Exception, "Channel {Label} failed", label), TaskContinuationOptions.OnlyOnFaulted);
    }

    private void Heard() => Interlocked.Exchange(ref _lastHeard, Environment.TickCount64);

    private async Task RunRpcAsync(TunnelChannel channel)
    {
        await foreach (var (message, _) in channel.Messages.ReadAllAsync(_closing.Token))
        {
            Heard();
            RpcHeader request;
            ReadOnlyMemory<byte> body;
            try
            {
                var (header, rest) = Envelope.Decode(message);
                request = JsonSerializer.Deserialize<RpcHeader>(header.Span, Json) ?? throw new InvalidDataException();
                body = rest;
            }
            catch (Exception e) when (e is InvalidDataException or JsonException)
            {
                continue;
            }
            switch (request.Method)
            {
                case "PING":
                    channel.Send(Envelope.Encode(JsonSerializer.SerializeToUtf8Bytes(new RpcHeader { Method = "PONG" }, Json), []), text: false);
                    break;
                case "PONG":
                    break;
                case "AUTH":
                    _device = request.Token is { Length: > 0 and < 200 } token ? token : null;
                    Reply(channel, new RpcHeader { Id = request.Id, Status = 200 }, []);
                    break;
                default:
                    var copy = body.ToArray();
                    _ = Task.Run(() => ForwardAsync(channel, request, copy));
                    break;
            }
        }
    }

    private static void Reply(TunnelChannel channel, RpcHeader header, ReadOnlySpan<byte> body) =>
        channel.Send(Envelope.Encode(JsonSerializer.SerializeToUtf8Bytes(header, Json), body), text: false);

    private async Task ForwardAsync(TunnelChannel channel, RpcHeader request, byte[] body)
    {
        if (request.Path is not { } path || !path.StartsWith("/api/", StringComparison.Ordinal) || request.Method is not ("GET" or "POST" or "PUT" or "DELETE"))
        {
            Reply(channel, new RpcHeader { Id = request.Id, Status = 400 }, []);
            return;
        }
        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), new Uri(_local, path));
            if (request.Method != "GET")
            {
                message.Content = new ByteArrayContent(body);
                message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.Type ?? "application/json");
                message.Headers.Add("Origin", _local.GetLeftPart(UriPartial.Authority));
            }
            AddCookie(message.Headers);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            timeout.CancelAfter(RequestTimeout);
            using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var bytes = await ReadLimitedAsync(response.Content, timeout.Token);
            string? device = null;
            if (response.IsSuccessStatusCode && path == "/api/pair")
            {
                device = _device = DeviceToken(response);
            }
            else if (response.IsSuccessStatusCode && path == "/api/unpair")
            {
                _device = null;
            }
            Reply(channel, new RpcHeader
            {
                Id = request.Id,
                Status = (int)response.StatusCode,
                Type = response.Content.Headers.ContentType?.ToString(),
                Device = device,
            }, bytes);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or FormatException)
        {
            Reply(channel, new RpcHeader { Id = request.Id, Status = 502 }, []);
        }
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpContent content, CancellationToken cancel)
    {
        await using var stream = await content.ReadAsStreamAsync(cancel);
        using var copy = new MemoryStream();
        var buffer = new byte[ChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancel)) > 0)
        {
            if (copy.Length + read > MaxResponseBytes)
            {
                throw new InvalidDataException("Response too big");
            }
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    private void AddCookie(HttpHeaders headers)
    {
        if (_device is { } device)
        {
            headers.Add("Cookie", $"{PublicServer.DeviceCookie}={device}");
        }
    }

    /// <summary>The token that pairing put in its cookie. The phone keeps it, since there is no cookie between it and this PC.</summary>
    private static string? DeviceToken(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return null;
        }
        var prefix = $"{PublicServer.DeviceCookie}=";
        foreach (var cookie in cookies)
        {
            if (cookie.StartsWith(prefix, StringComparison.Ordinal))
            {
                var end = cookie.IndexOf(';');
                return cookie[prefix.Length..(end < 0 ? cookie.Length : end)];
            }
        }
        return null;
    }

    /// <summary>The first message of a <c>ws</c> or <c>get</c> channel says how it went, as an HTTP status.</summary>
    private static void SendStatus(TunnelChannel channel, int status, string? type = null) =>
        channel.SendText(JsonSerializer.Serialize(new RpcHeader { Status = status, Type = type }, Json));

    private async Task RunStreamAsync(TunnelChannel channel, string path)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _ = channel.Closed.ContinueWith(_ => stop.Cancel(), TaskScheduler.Default);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(_local, path));
            AddCookie(message.Headers);
            using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, stop.Token);
            SendStatus(channel, (int)response.StatusCode, response.Content.Headers.ContentType?.ToString());
            if (!response.IsSuccessStatusCode)
            {
                return;
            }
            await using var stream = await response.Content.ReadAsStreamAsync(stop.Token);
            var buffer = new byte[ChunkBytes];
            int read;
            while ((read = await stream.ReadAsync(buffer, stop.Token)) > 0)
            {
                if (channel.Buffered > MaxStreamBacklog)
                {
                    _logger.LogInformation("Phone {Peer} cannot keep up with {Path}: starting again", Peer, path);
                    return;
                }
                if (!channel.Send(buffer.AsMemory(0, read), text: false))
                {
                    return;
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            // The phone closed it, or the server did.
        }
        finally
        {
            channel.Close();
        }
    }

    private async Task RunSocketAsync(TunnelChannel channel, string path)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _ = channel.Closed.ContinueWith(_ => stop.Cancel(), TaskScheduler.Default);
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Origin", _local.GetLeftPart(UriPartial.Authority));
        if (_device is { } device)
        {
            socket.Options.SetRequestHeader("Cookie", $"{PublicServer.DeviceCookie}={device}");
        }
        try
        {
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_local.Port}{path}"), stop.Token);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException)
        {
            SendStatus(channel, socket.HttpStatusCode is var status and not 0 ? (int)status : 502);
            channel.Close();
            return;
        }
        SendStatus(channel, 101);
        var toPhone = Task.Run(() => PumpToPhoneAsync(socket, channel, stop.Token));
        var toHost = Task.Run(() => PumpToHostAsync(channel, socket, stop.Token));
        await Task.WhenAny(toPhone, toHost);
        await stop.CancelAsync();
        await WebServer.CloseAsync(socket, WebSocketCloseStatus.NormalClosure);
        channel.Close();
        await Task.WhenAll(toPhone, toHost).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task PumpToPhoneAsync(ClientWebSocket socket, TunnelChannel channel, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), stop);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }
                if (!channel.Send(message.GetBuffer().AsMemory(0, (int)message.Length), result.MessageType == WebSocketMessageType.Text))
                {
                    return;
                }
                message.SetLength(0);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // Closed on one side.
        }
    }

    private async Task PumpToHostAsync(TunnelChannel channel, ClientWebSocket socket, CancellationToken stop)
    {
        try
        {
            await foreach (var (data, text) in channel.Messages.ReadAllAsync(stop))
            {
                Heard();
                await socket.SendAsync(data, text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, stop);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // Closed on one side.
        }
    }

    /// <summary>The header of a request or a response of the <c>rpc</c> channel, and the first message of the others.</summary>
    private sealed class RpcHeader
    {
        public int? Id { get; init; }
        public string? Method { get; init; }
        public string? Path { get; init; }
        public string? Type { get; init; }
        public string? Token { get; init; }
        public int? Status { get; init; }
        public string? Device { get; init; }
    }
}
