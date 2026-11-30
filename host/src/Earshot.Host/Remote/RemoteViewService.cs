using System.Net.WebSockets;
using Earshot.Core.Remote;
using Earshot.Host.Infrastructure;
using Earshot.Host.Power;
using Earshot.Host.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Remote;

/// <summary>
/// The remote view: off until a phone asks for it, and off again when it closes it. Only one phone at a time; if another one opens
/// it, the first one is told and its session ends.
/// </summary>
public sealed class RemoteViewService : IDisposable
{
    private const int MaxMessageBytes = 16 * 1024;

    private readonly HostApp _host;
    private readonly PowerService _power;
    private readonly ILogger<RemoteViewService> _logger;
    private readonly EncoderSelector _encoders;
    private readonly WindowCatalog _windows;
    private readonly Lock _lock = new();
    private RemoteSession? _session;

    public RemoteViewService(HostApp host, PowerService power)
    {
        _host = host;
        _power = power;
        _logger = host.Loggers.CreateLogger<RemoteViewService>();
        _encoders = new EncoderSelector(host.Ffmpeg, _logger);
        // In safe mode only the window of the tests exists. Without one, none does.
        _windows = new WindowCatalog(host.Options.RemoteOnly ?? (host.Options.Safe ? "" : null));
    }

    public event Action? ActiveChanged;

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _session is not null;
            }
        }
    }

    public string? EncoderName => _encoders.Selected?.Codec;

    public IReadOnlyList<WindowInfo> ListWindows() => _windows.List();

    public void Map(WebApplication app, Func<HttpContext, ConnectionLifetime> createLifetime)
    {
        app.MapGet("/api/remote/windows", () =>
        {
            var target = _host.Config.Read(c => c.Remote.TargetProcess);
            return Results.Json(ListWindows().Select(w => new
            {
                id = w.Handle.ToString(),
                w.ProcessName,
                w.Title,
                selected = string.Equals(w.ProcessName, target, StringComparison.OrdinalIgnoreCase),
            }));
        });
        app.MapGet("/api/remote/icon/{id}", (string id) =>
            nint.TryParse(id, out var handle) && _windows.Find(handle) is not null && _windows.ReadIcon(handle) is { } png
                ? Results.Bytes(png, "image/png")
                : Results.NotFound());
        app.MapGet("/api/remote/ws", async (HttpContext context) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            using var lifetime = createLifetime(context);
            await ServeAsync(socket, lifetime.Token);
        });
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _session?.Close("closed");
        }
    }

    private async Task ServeAsync(WebSocket socket, CancellationToken cancel)
    {
        try
        {
            var text = await WebServer.ReceiveTextAsync(socket, new byte[MaxMessageBytes], cancel);
            if (text is null || RemoteMessage.Parse(text) is not { Type: "start" } start)
            {
                return;
            }
            if (FindWindow(start.Window) is not { } window)
            {
                await RefuseAsync(socket, "noWindow");
                return;
            }
            var profile = start.Jpeg ? null : await _encoders.SelectAsync();
            if (profile is null && !start.Jpeg)
            {
                await RefuseAsync(socket, "noEncoder");
                return;
            }
            _host.Config.Update(c => c.Remote.TargetProcess = window.ProcessName);
            using var session = new RemoteSession(socket, window, profile, _host.Ffmpeg.Find(), start.VideoQuality, _host.System.IsSessionLocked, TimeProvider.System, _logger, cancel);
            await RunAsync(session, window);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
        {
            // Connection lost.
        }
    }

    private async Task RunAsync(RemoteSession session, WindowInfo window)
    {
        lock (_lock)
        {
            _session?.Close("taken");
            _session = session;
        }
        _logger.LogInformation("Remote view opened: {Process}", window.ProcessName);
        // A window is not drawn while the display is off.
        _power.SetRemoteViewOpen(true);
        ActiveChanged?.Invoke();
        try
        {
            await session.RunAsync();
        }
        finally
        {
            bool isLast;
            lock (_lock)
            {
                isLast = _session == session;
                if (isLast)
                {
                    _session = null;
                }
            }
            if (isLast)
            {
                _power.SetRemoteViewOpen(false);
                _logger.LogInformation("Remote view closed");
                ActiveChanged?.Invoke();
            }
        }
    }

    /// <summary>The window the phone chose, or else the one of the remembered program.</summary>
    private WindowInfo? FindWindow(string? id)
    {
        if (id is not null)
        {
            return nint.TryParse(id, out var handle) ? _windows.Find(handle) : null;
        }
        return _host.Config.Read(c => c.Remote.TargetProcess) is { } process ? _windows.FindByProcess(process) : null;
    }

    private static async Task RefuseAsync(WebSocket socket, string reason)
    {
        var message = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { type = "closed", reason });
        await socket.SendAsync(message, WebSocketMessageType.Text, true, CancellationToken.None);
        await WebServer.CloseAsync(socket, WebSocketCloseStatus.NormalClosure);
    }
}
