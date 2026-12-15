using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Host.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Media;

/// <summary>
/// WebSocket server that players with a WebNowPlaying integration connect to. The protocol is described in
/// docs/PLAYER-BRIDGE.md.
/// </summary>
public sealed class PlayerBridge : IMediaController, IAsyncDisposable
{
    private const int MaxPlayers = 16;
    private const int MaxErrorsLogged = 10;
    private static readonly TimeSpan RetryBind = TimeSpan.FromSeconds(30);

    /// <summary>A search can take a few seconds in the player.</summary>
    private static readonly TimeSpan LibraryTimeout = TimeSpan.FromSeconds(15);

    private readonly int _port;
    private readonly ConfigStore _config;
    private readonly CoverCache _covers;
    private readonly TimeProvider _clock;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger<PlayerBridge> _logger;
    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _lock = new();
    private readonly List<Connection> _connections = [];
    private WebApplication? _app;
    private Task? _startup;
    private long _lastAsk;

    public PlayerBridge(int port, ConfigStore config, CoverCache covers, TimeProvider clock, ILoggerFactory loggers)
    {
        _port = port;
        _config = config;
        _covers = covers;
        _clock = clock;
        _loggers = loggers;
        _logger = loggers.CreateLogger<PlayerBridge>();
    }

    public event Action? Changed;

    /// <summary>Problem to show in the settings panel, or null.</summary>
    public string? Error { get; private set; }

    public bool IsAvailable => Active is not null;

    public MediaSnapshot Current
    {
        get
        {
            if (Active is not { } connection)
            {
                return MediaSnapshot.Empty;
            }
            var snapshot = connection.Player.ToSnapshot(_covers.KeyOf(connection.Player.CoverUrl));
            return snapshot with { Can = snapshot.Can with { Library = LibraryConnection is not null } };
        }
    }

    /// <summary>A connected player can browse its lists, search, and play, queue or like songs.</summary>
    public bool HasLibrary => LibraryConnection is not null;

    /// <summary>The player in charge if it can, or else the last one that said it can.</summary>
    private Connection? LibraryConnection
    {
        get
        {
            if (Active is { HasLibrary: true } active)
            {
                return active;
            }
            lock (_lock)
            {
                return _connections.LastOrDefault(c => c.HasLibrary);
            }
        }
    }

    /// <summary>The last one that started playing. Ties go to the last one that connected.</summary>
    private Connection? Active
    {
        get
        {
            lock (_lock)
            {
                return _connections.Where(c => c.IsIdentified).OrderBy(c => c.Player.StartedPlayingAt).LastOrDefault();
            }
        }
    }

    /// <summary>Port it ended up listening on. Useful when the requested one was 0.</summary>
    public int? ListeningPort { get; private set; }

    /// <summary>Starts listening. If the port is taken, keeps trying in the background and the rest of Earshot works normally.</summary>
    public async Task StartAsync()
    {
        if (!await TryListenAsync())
        {
            _startup = Task.Run(async () =>
            {
                while (!_closing.IsCancellationRequested)
                {
                    await Task.Delay(RetryBind, _closing.Token);
                    if (await TryListenAsync())
                    {
                        return;
                    }
                }
            });
        }
    }

    public async Task ExecuteAsync(MediaCommand command)
    {
        if (Active is not { } connection)
        {
            return;
        }
        string? message;
        lock (connection)
        {
            message = WnpProtocol.Format(command, Current with { State = connection.Player.ExpectedState });
            if (message == WnpProtocol.Toggle)
            {
                connection.Player.OnToggleSent();
            }
        }
        if (message is not null)
        {
            await connection.SendAsync(message);
        }
    }

    /// <summary>Sends one request of <see cref="LibraryProtocol"/> and waits for its answer.</summary>
    /// <exception cref="LibraryException">No player can answer, it took too long, or it refused.</exception>
    public async Task<JsonElement> AskLibraryAsync(string op, JsonObject? args, CancellationToken cancel)
    {
        var connection = LibraryConnection ?? throw new LibraryException(LibraryFailure.Unavailable, "No player can browse its library");
        var id = Interlocked.Increment(ref _lastAsk).ToString(CultureInfo.InvariantCulture);
        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Pending[id] = answer;
        try
        {
            if (connection.IsClosed || connection.Socket.State != WebSocketState.Open)
            {
                throw new LibraryException(LibraryFailure.Unavailable, "The player disconnected");
            }
            await connection.SendAsync(LibraryProtocol.FormatAsk(id, op, args));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closing.Token);
            timeout.CancelAfter(LibraryTimeout);
            var body = await answer.Task.WaitAsync(timeout.Token);
            if (LibraryProtocol.ErrorOf(body) is { } error)
            {
                _logger.LogInformation("The player could not do {Op}: {Error}", op, error);
                throw new LibraryException(LibraryFailure.Refused, error);
            }
            return body;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested && !_closing.IsCancellationRequested)
        {
            throw new LibraryException(LibraryFailure.Timeout, "The player did not answer");
        }
        finally
        {
            connection.Pending.TryRemove(id, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        if (_startup is not null)
        {
            await _startup.ContinueWith(_ => { }, TaskScheduler.Default);
        }
        if (_app is not null)
        {
            await WebServer.StopAsync(_app);
        }
    }

    private async Task<bool> TryListenAsync()
    {
        if (!IsFree(_port))
        {
            OnPortTaken();
            return false;
        }
        var app = WebServer.Create(IPAddress.Loopback, _port, _loggers);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        app.Run(AcceptAsync);
        try
        {
            await app.StartAsync();
        }
        catch (Exception e) when (e is IOException or SocketException)
        {
            OnPortTaken();
            await app.DisposeAsync();
            return false;
        }
        _app = app;
        ListeningPort = WebServer.PortOf(app);
        Error = null;
        _logger.LogInformation("Player bridge listening on 127.0.0.1:{Port}", ListeningPort);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Asked before starting the web server, because a start that fails writes a long error to the log, and this is tried again
    /// every 30 seconds.
    /// </summary>
    private static bool IsFree(int port)
    {
        if (port == 0)
        {
            return true;
        }
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, port);
            probe.Start();
            probe.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>In use, or reserved by Windows for something else.</summary>
    private void OnPortTaken()
    {
        if (Error is null)
        {
            Error = $"Port {_port} is not available (another program uses it), so players cannot connect. Using the Windows media controls only.";
            _logger.LogWarning("{Error}", Error);
            Changed?.Invoke();
        }
    }

    private async Task AcceptAsync(HttpContext context)
    {
        var allowed = _config.Read(c => c.Bridge.AllowedOrigins.ToList());
        var origin = context.Request.Headers.Origin.ToString();
        if (!context.WebSockets.IsWebSocketRequest
            || (allowed.Count > 0 && !allowed.Contains(origin, StringComparer.OrdinalIgnoreCase))
            || Count() >= MaxPlayers)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var connection = new Connection(socket, new WnpPlayer(_clock));
        lock (_lock)
        {
            _connections.Add(connection);
        }
        _logger.LogInformation("Player connected");
        try
        {
            await connection.SendAsync(WnpProtocol.Handshake);
            await ReceiveAsync(connection);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
        {
            // The player closed or the program is closing.
        }
        finally
        {
            lock (_lock)
            {
                _connections.Remove(connection);
            }
            connection.FailPending();
            _logger.LogInformation("Player disconnected");
            Changed?.Invoke();
        }
    }

    private async Task ReceiveAsync(Connection connection)
    {
        // Answers about the library can be long. Every other message is small.
        var buffer = new byte[LibraryProtocol.MaxResultBytes];
        while (await WebServer.ReceiveTextAsync(connection.Socket, buffer, _closing.Token) is { } message)
        {
            if (message.Length > WnpProtocol.MaxMessageBytes
                && !(connection.HasLibrary && message.StartsWith(LibraryProtocol.Result + " ", StringComparison.Ordinal)))
            {
                await WebServer.CloseAsync(connection.Socket, WebSocketCloseStatus.MessageTooBig);
                return;
            }
            if (message.StartsWith("ERROR", StringComparison.Ordinal))
            {
                // Any page on this PC can connect, so the log takes a few of these, on one line each.
                if (++connection.ErrorsLogged <= MaxErrorsLogged)
                {
                    _logger.LogInformation("The player reports: {Message}", OneLine(message, 300));
                }
                continue;
            }
            if (OnLibraryMessage(connection, message))
            {
                continue;
            }
            if (connection.Player.Apply(message))
            {
                connection.IsIdentified = true;
                if (message.StartsWith("COVER ", StringComparison.Ordinal))
                {
                    DownloadCover(connection, connection.Player.CoverUrl);
                }
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Handles the messages of the library extension. Returns false for every other message.</summary>
    private bool OnLibraryMessage(Connection connection, string message)
    {
        var (key, value) = WnpProtocol.Parse(message);
        switch (key)
        {
            case LibraryProtocol.Announce:
                var hadLibrary = connection.HasLibrary;
                connection.HasLibrary = value.Trim() == LibraryProtocol.Revision;
                if (connection.HasLibrary != hadLibrary)
                {
                    _logger.LogInformation("The player {Can} browse its library", connection.HasLibrary ? "can" : "cannot");
                    Changed?.Invoke();
                }
                return true;
            case LibraryProtocol.Result:
                if (LibraryProtocol.TryParseResult(value, out var id, out var body) && connection.Pending.TryRemove(id, out var answer))
                {
                    answer.TrySetResult(body);
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// One download at a time for each player, and only the newest cover waits: a page that sends thousands of addresses gets
    /// one download, not thousands.
    /// </summary>
    private void DownloadCover(Connection connection, string? url)
    {
        if (url is null || _covers.KeyOf(url) is not null)
        {
            return;
        }
        lock (connection)
        {
            if (connection.CoverDownloading)
            {
                connection.NextCover = url;
                return;
            }
            connection.CoverDownloading = true;
        }
        Task.Run(async () =>
        {
            var next = url;
            while (next is not null)
            {
                if (await _covers.DownloadAsync(next) is not null)
                {
                    Changed?.Invoke();
                }
                lock (connection)
                {
                    next = connection.NextCover;
                    connection.NextCover = null;
                    connection.CoverDownloading = next is not null;
                }
            }
        });
    }

    private static string OneLine(string text, int max)
    {
        var line = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        return line.Length > max ? line[..max] : line;
    }

    private int Count()
    {
        lock (_lock)
        {
            return _connections.Count;
        }
    }

    private sealed class Connection(WebSocket socket, WnpPlayer player)
    {
        private readonly SemaphoreSlim _sending = new(1);
        private bool _closed;

        public WebSocket Socket => socket;
        public WnpPlayer Player => player;

        /// <summary>It has sent something valid, so it is really a player.</summary>
        public bool IsIdentified { get; set; }

        /// <summary>It said that it understands <see cref="LibraryProtocol"/>.</summary>
        public bool HasLibrary { get; set; }

        /// <summary>A cover is being downloaded for it, and the newest one it asked for meanwhile. Both under a lock of it.</summary>
        public bool CoverDownloading { get; set; }
        public string? NextCover { get; set; }

        public int ErrorsLogged { get; set; }

        /// <summary>Requests about the library waiting for their answer, by id.</summary>
        public ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> Pending { get; } = new();

        /// <summary>Set before the waiting requests fail, so a request made at that moment does not wait for nothing.</summary>
        public bool IsClosed => Volatile.Read(ref _closed);

        public void FailPending()
        {
            Volatile.Write(ref _closed, true);
            foreach (var id in Pending.Keys)
            {
                if (Pending.TryRemove(id, out var answer))
                {
                    answer.TrySetException(new LibraryException(LibraryFailure.Unavailable, "The player disconnected"));
                }
            }
        }

        public async Task SendAsync(string message)
        {
            await _sending.WaitAsync();
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);
                }
            }
            catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
            {
                // It just closed.
            }
            finally
            {
                _sending.Release();
            }
        }
    }
}
