using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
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
    private static readonly TimeSpan RetryBind = TimeSpan.FromSeconds(30);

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
            var player = Active?.Player;
            return player?.ToSnapshot(_covers.KeyOf(player.CoverUrl)) ?? MediaSnapshot.Empty;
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
            _logger.LogInformation("Player disconnected");
            Changed?.Invoke();
        }
    }

    private async Task ReceiveAsync(Connection connection)
    {
        var buffer = new byte[WnpProtocol.MaxMessageBytes];
        while (await WebServer.ReceiveTextAsync(connection.Socket, buffer, _closing.Token) is { } message)
        {
            if (message.StartsWith("ERROR", StringComparison.Ordinal))
            {
                _logger.LogInformation("The player reports: {Message}", message);
                continue;
            }
            if (connection.Player.Apply(message))
            {
                connection.IsIdentified = true;
                if (message.StartsWith("COVER ", StringComparison.Ordinal))
                {
                    DownloadCover(connection.Player.CoverUrl);
                }
                Changed?.Invoke();
            }
        }
    }

    private void DownloadCover(string? url)
    {
        if (url is null || _covers.KeyOf(url) is not null)
        {
            return;
        }
        Task.Run(async () =>
        {
            if (await _covers.DownloadAsync(url) is not null)
            {
                Changed?.Invoke();
            }
        });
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

        public WebSocket Socket => socket;
        public WnpPlayer Player => player;

        /// <summary>It has sent something valid, so it is really a player.</summary>
        public bool IsIdentified { get; set; }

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
