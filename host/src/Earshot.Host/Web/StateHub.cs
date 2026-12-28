using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Earshot.Core.Media;
using Earshot.Core.Playback;
using Earshot.Core.Setup;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Earshot.Host.Media;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Web;

/// <summary>Everything the phone needs to draw its screen.</summary>
public sealed record PhoneState(
    string Type, MediaSnapshot Media, IReadOnlyList<MediaSessionInfo> Sessions, AudioState Audio, bool PausedByEarshot, bool RemoteViewActive,
    string HostName, DateTimeOffset Now)
{
    /// <summary>How this phone reaches the PC. Each one has its own.</summary>
    public ConnectionKind Connection { get; init; }

    /// <summary>Windows may restart by itself, and Earshot does not start until somebody signs in.</summary>
    public bool RestartPending { get; init; }

    /// <summary>Version of Earshot on the PC. The phone tells the user when it changes.</summary>
    public string Version { get; init; } = "";

    /// <summary>Media apps that have played on the PC, which the phone offers to open when none is open.</summary>
    public IReadOnlyList<PlayerAppInfo> Players { get; init; } = [];

    /// <summary>The Earshot extension for Spicetify is installed or connected, so the phone stops suggesting it.</summary>
    public bool PlayerExtension { get; init; }
}

/// <param name="Loopback">There is no virtual cable, so the speakers of the PC sound too.</param>
public sealed record AudioState(bool Loopback, string? Error, bool StreamingPaused, int Listeners);

/// <summary>
/// Pushes the state to every connected phone whenever something changes, and receives from them whether they are listening.
/// The keep-alive of this WebSocket is what tells a dead phone from a live one.
/// </summary>
public sealed class StateHub : IDisposable
{
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan KeepAliveTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Sent when there is nothing else to say, so the phone notices a dead connection.</summary>
    private const string Ping = """{"type":"ping"}""";

    private const int MaxMessageBytes = 4096;

    /// <summary>Changes come in bursts. They are sent together.</summary>
    private static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(60);

    private readonly ConcurrentDictionary<Guid, Client> _clients = new();
    private readonly IMediaController _media;
    private readonly IMediaSessionList? _sessions;
    private readonly AudioHub _audio;
    private readonly ListenerTracker _listeners;
    private readonly PlaybackCoordinator _playback;
    private readonly TimeProvider _clock;
    private readonly ILogger<StateHub> _logger;
    private readonly Timer _timer;
    private int _pending;

    public StateHub(
        IMediaController media, IMediaSessionList? sessions, AudioHub audio, ListenerTracker listeners, PlaybackCoordinator playback, TimeProvider clock,
        ILogger<StateHub> logger)
    {
        _logger = logger;
        _media = media;
        _sessions = sessions;
        _audio = audio;
        _listeners = listeners;
        _playback = playback;
        _clock = clock;
        _timer = new Timer(_ => Push());
        media.Changed += Notify;
        listeners.CountChanged += _ => Notify();
    }

    /// <summary>Set by the remote view.</summary>
    public Func<bool> IsRemoteViewActive { get; set; } = () => false;

    /// <summary>How the phone with this address is connected.</summary>
    public Func<string?, ConnectionKind> ConnectionOf { get; set; } = _ => ConnectionKind.Unknown;

    public Func<bool> IsRestartPending { get; set; } = () => false;

    public Func<IReadOnlyList<PlayerAppInfo>> Players { get; set; } = () => [];

    public Func<bool> HasPlayerExtension { get; set; } = () => false;

    public bool HasClients => !_clients.IsEmpty;

    public PhoneState Current => new(
        "state",
        _media.Current,
        _sessions?.Sessions ?? [],
        new AudioState(_audio.IsLoopback, _audio.Error, _audio.Paused, _listeners.Count),
        _playback.PausedByEarshot,
        IsRemoteViewActive(),
        Environment.MachineName,
        _clock.GetUtcNow())
    {
        RestartPending = IsRestartPending(),
        // Only needed when nothing is open.
        Players = _media.IsAvailable ? [] : Players(),
        Version = typeof(StateHub).Assembly.GetName().Version?.ToString(3) ?? "",
        PlayerExtension = HasPlayerExtension(),
    };

    /// <summary>Sends the new state soon.</summary>
    public void Notify()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            _timer.Change(Coalesce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Serves one phone until it disconnects.</summary>
    /// <param name="address">Its address inside the tailnet, if it is known.</param>
    public async Task RunAsync(WebSocket socket, string clientId, string? address, CancellationToken cancel)
    {
        var id = Guid.NewGuid();
        // Only the last state matters, so a slow phone never accumulates old ones.
        var client = new Client(Channel.CreateBounded<string>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }), address);
        _clients[id] = client;
        _listeners.SocketOpened(clientId);
        Send(client, Current);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var sending = SendAsync(socket, client.Outgoing.Reader, stop.Token);
        try
        {
            var buffer = new byte[MaxMessageBytes];
            while (await WebServer.ReceiveTextAsync(socket, buffer, cancel) is { } message)
            {
                OnMessage(clientId, message);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
        {
            // Connection lost.
        }
        finally
        {
            _clients.TryRemove(id, out _);
            _listeners.SocketClosed(clientId);
            await stop.CancelAsync();
            await sending;
        }
    }

    public void Dispose() => _timer.Dispose();

    private void OnMessage(string clientId, string message)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<PhoneMessage>(message, WebServer.Json);
            if (parsed?.Type == "listening")
            {
                _listeners.SetWantsToListen(clientId, parsed.Value);
            }
        }
        catch (JsonException)
        {
            // Not ours.
        }
    }

    private void Push()
    {
        Interlocked.Exchange(ref _pending, 0);
        try
        {
            var state = Current;
            foreach (var client in _clients.Values)
            {
                Send(client, state);
            }
        }
        catch (Exception e)
        {
            // An exception in a timer would end the program.
            _logger.LogError(e, "The state cannot be read");
        }
    }

    private void Send(Client client, PhoneState state) =>
        client.Outgoing.Writer.TryWrite(JsonSerializer.Serialize(state with { Connection = ConnectionOf(client.Address) }, WebServer.Json));

    private static async Task SendAsync(WebSocket socket, ChannelReader<string> messages, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var message = await NextAsync(messages, cancel);
                await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, cancel);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // Connection lost.
        }
    }

    private static async Task<string> NextAsync(ChannelReader<string> messages, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(KeepAliveInterval);
        try
        {
            return await messages.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return Ping;
        }
    }

    private sealed record Client(Channel<string> Outgoing, string? Address);

    private sealed record PhoneMessage(string? Type, bool Value);
}
