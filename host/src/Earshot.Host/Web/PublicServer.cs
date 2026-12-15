using System.Net;
using Earshot.Core.Audio;
using Earshot.Core.Auth;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Core.Playback;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Earshot.Host.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Web;

/// <summary>
/// The server that phones reach through Tailscale. It listens on loopback, but requests that come from Tailscale also come
/// from loopback, so being local proves nothing: everything under /api needs the cookie of a paired device.
/// </summary>
public sealed class PublicServer : IAsyncDisposable
{
    public const string DeviceCookie = "__Host-earshot";

    private const int MaxPairFailuresPerMinute = 10;
    private const string DeviceItem = "device";

    private static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(400);

    /// <summary>A write that takes longer than this means that the phone is gone.</summary>
    private static readonly TimeSpan StreamWriteTimeout = TimeSpan.FromSeconds(20);

    private readonly HostApp _host;
    private readonly ILogger<PublicServer> _logger;
    private readonly WebApplication _app;
    private readonly EmbeddedWeb _web = new("app");
    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _pairLock = new();
    private readonly Queue<DateTimeOffset> _pairFailures = new();

    public PublicServer(HostApp host, int port)
    {
        _host = host;
        _logger = host.Loggers.CreateLogger<PublicServer>();
        _app = WebServer.Create(IPAddress.Loopback, port, host.Loggers);
        _app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = StateHub.KeepAliveInterval,
            KeepAliveTimeout = StateHub.KeepAliveTimeout,
        });
        _app.Use(GuardAsync);
        _app.UseRouting();
        _app.UseEndpoints(_ => { });
        MapEndpoints();
        _app.MapFallback("{*path}", ServeAppAsync);
    }

    public int Port => WebServer.PortOf(_app);

    public Task StartAsync() => _app.StartAsync();

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        await WebServer.StopAsync(_app);
    }

    private static DeviceRecord Device(HttpContext context) => (DeviceRecord)context.Items[DeviceItem]!;

    /// <summary>Checks that apply to every request.</summary>
    private async Task GuardAsync(HttpContext context, RequestDelegate next)
    {
        WebServer.SetSecurityHeaders(context);
        var request = context.Request;

        if (!RequestPolicy.IsHostAllowed(request.Host.Host, AllowedHosts()))
        {
            context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
            return;
        }
        if (!RequestPolicy.IsForwardedFromTailnet(request.Headers["X-Forwarded-For"]))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var changesState = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);
        var needsOrigin = changesState || context.WebSockets.IsWebSocketRequest;
        if (!RequestPolicy.IsOriginAllowed(request.Headers.Origin, request.Host.Value, needsOrigin))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (request.Path.StartsWithSegments("/api") && !RequestPolicy.IsFetchSiteAllowed(request.Headers["Sec-Fetch-Site"]))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (request.Path.StartsWithSegments("/api") && !request.Path.StartsWithSegments("/api/pair"))
        {
            var device = _host.Devices.Validate(request.Cookies[DeviceCookie]);
            if (device is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            context.Items[DeviceItem] = device;
            context.Response.Headers.CacheControl = "no-store";
        }
        await next(context);
    }

    private IEnumerable<string> AllowedHosts()
    {
        var hosts = _host.Config.Read(c => c.Network.ExtraHosts.ToList());
        if (_host.Tailscale.DnsName is { } name)
        {
            hosts.Add(name);
        }
        return hosts;
    }

    private void MapEndpoints()
    {
        _app.MapGet("/health", () => Results.Json(new { status = "ok" }));
        _app.MapPost("/api/pair", PairAsync);
        _app.MapGet("/api/session", (HttpContext context) => Results.Json(new { device = Device(context).Name }));
        _app.MapGet("/api/state", () => Results.Json(_host.State.Current, WebServer.Json));
        _app.MapGet("/api/ws", StateSocketAsync);
        _app.MapGet("/api/stream", StreamAsync);
        _app.MapGet("/api/cover/{key}", ServeCover);
        _app.MapPost("/api/media/select", SelectSession);
        _app.MapPost("/api/media/{command}", ExecuteAsync);
        _app.MapPost("/api/players/open", (SelectRequest request) =>
            request.Id is { } id && _host.PlayerApps.Open(id) ? Results.NoContent() : Results.NotFound());
        _app.MapPost("/api/unpair", Unpair);
        MapLibrary();
        _host.RemoteView.Map(_app, Lifetime);
    }

    /// <summary>The lists and songs of the player. Each one is a request to the player, which answers through the bridge.</summary>
    private void MapLibrary()
    {
        var library = _host.Library;
        _app.MapGet("/api/library/lists", (Func<HttpContext, Task<IResult>>)(context =>
            LibraryAsync(context, async cancel => Results.Json(new { items = await library.ListsAsync(cancel) }, WebServer.Json))));
        _app.MapGet("/api/library/tracks", (HttpContext context, string? list, int? offset) =>
            !LibraryProtocol.IsValidId(list) || offset is < 0 or > 100_000
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel => Results.Json(await library.TracksAsync(list!, offset ?? 0, cancel), WebServer.Json)));
        _app.MapGet("/api/library/search", (HttpContext context, string? q) =>
            q?.Trim() is not { Length: > 0 and <= LibraryProtocol.MaxQueryLength } query
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel => Results.Json(await library.SearchAsync(query, cancel), WebServer.Json)));
        _app.MapPost("/api/library/play", (HttpContext context, LibraryRequest request) =>
            (request.List is null && request.Track is null)
            || (request.List is not null && !LibraryProtocol.IsValidId(request.List))
            || (request.Track is not null && !LibraryProtocol.IsValidId(request.Track))
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel =>
                {
                    await library.PlayAsync(request.List, request.Track, cancel);
                    return Results.NoContent();
                }));
        _app.MapPost("/api/library/queue", (HttpContext context, LibraryRequest request) =>
            !LibraryProtocol.IsValidId(request.Track)
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel =>
                {
                    await library.QueueAsync(request.Track!, cancel);
                    return Results.NoContent();
                }));
        _app.MapPost("/api/library/add", (HttpContext context, LibraryRequest request) =>
            !LibraryProtocol.IsValidId(request.List) || !LibraryProtocol.IsValidId(request.Track)
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel =>
                {
                    await library.AddAsync(request.List!, request.Track!, cancel);
                    return Results.NoContent();
                }));
        _app.MapGet("/api/library/now", (Func<HttpContext, Task<IResult>>)(context =>
            LibraryAsync(context, async cancel => Results.Json(new { item = await library.NowAsync(cancel) }, WebServer.Json))));
        _app.MapPost("/api/library/like", (HttpContext context, LibraryRequest request) =>
            !LibraryProtocol.IsValidId(request.Track) || request.Liked is not { } liked
                ? Task.FromResult(Results.BadRequest())
                : LibraryAsync(context, async cancel => Results.Json(new { liked = await library.LikeAsync(request.Track!, liked, cancel) })));
        _app.MapGet("/api/library/picture/{key}", async (HttpContext context, string key) =>
        {
            if (await library.PictureAsync(key) is not { } picture)
            {
                return Results.NotFound();
            }
            context.Response.Headers.CacheControl = "private, max-age=604800";
            return Results.Bytes(picture.Data, picture.ContentType);
        });
    }

    /// <summary>Runs a request to the player and turns its failures into answers the phone understands.</summary>
    private async Task<IResult> LibraryAsync(HttpContext context, Func<CancellationToken, Task<IResult>> ask)
    {
        try
        {
            return await ask(context.RequestAborted);
        }
        catch (LibraryException e)
        {
            var status = e.Failure switch
            {
                LibraryFailure.Unavailable => StatusCodes.Status503ServiceUnavailable,
                LibraryFailure.Timeout => StatusCodes.Status504GatewayTimeout,
                _ => StatusCodes.Status502BadGateway,
            };
            return Results.Json(new { error = e.Failure.ToString().ToLowerInvariant() }, statusCode: status);
        }
    }

    private async Task ServeAppAsync(HttpContext context)
    {
        if (!await _web.TryServeAsync(context, "/", "/pair"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
    }

    private IResult PairAsync(HttpContext context, PairRequest request)
    {
        bool accepted;
        if (request.Token is { Length: > 0 and < 200 } token)
        {
            // Nobody guesses 256 random bits, so a wrong link counts for nothing: a page that opens /pair with junk cannot
            // block pairing for everybody else.
            accepted = _host.Pairing.RedeemLink(token);
        }
        else if (request.Code is { Length: 6 } code)
        {
            if (TooManyPairFailures())
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            accepted = _host.Pairing.RedeemCode(code);
            if (!accepted)
            {
                lock (_pairLock)
                {
                    _pairFailures.Enqueue(_host.Clock.GetUtcNow());
                }
            }
        }
        else
        {
            accepted = false;
        }
        if (!accepted)
        {
            _logger.LogWarning("Pairing rejected");
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        var (device, deviceToken) = _host.Devices.Add(request.Name);
        context.Response.Cookies.Append(DeviceCookie, deviceToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = CookieLifetime,
        });
        _logger.LogInformation("Phone paired: {Name}", device.Name);
        return Results.Json(new { device = device.Name });
    }

    private bool TooManyPairFailures()
    {
        lock (_pairLock)
        {
            var now = _host.Clock.GetUtcNow();
            while (_pairFailures.TryPeek(out var oldest) && now - oldest > TimeSpan.FromMinutes(1))
            {
                _pairFailures.Dequeue();
            }
            return _pairFailures.Count >= MaxPairFailuresPerMinute;
        }
    }

    private IResult Unpair(HttpContext context)
    {
        _host.Devices.Revoke(Device(context).Id);
        context.Response.Cookies.Delete(DeviceCookie, new CookieOptions { Secure = true, Path = "/" });
        return Results.NoContent();
    }

    private async Task StateSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var lifetime = Lifetime(context);
        await _host.State.RunAsync(socket, ClientId(context), TailnetAddress(context), lifetime.Token);
    }

    /// <summary>
    /// Where the phone is inside the tailnet, according to Tailscale, which is who the request comes from. It only chooses which
    /// connection to describe, so it does not matter that somebody on this PC could invent it.
    /// </summary>
    private static string? TailnetAddress(HttpContext context) =>
        IPAddress.TryParse(context.Request.Headers["X-Forwarded-For"].ToString().Split(',')[^1].Trim(), out var address) ? address.ToString() : null;

    /// <summary>
    /// Fragmented MP4 that never ends. The phone reads it with fetch and feeds it to Media Source Extensions.
    /// </summary>
    private async Task StreamAsync(HttpContext context)
    {
        if (AudioProfile.ByName(context.Request.Query["quality"]) is not { } profile)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        var clientId = ClientId(context);
        using var lifetime = Lifetime(context);
        var stop = lifetime.Token;
        void OnLost(string lost)
        {
            if (lost == clientId)
            {
                lifetime.Stop();
            }
        }

        context.Response.ContentType = "audio/mp4";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        _host.Listeners.ClientLost += OnLost;
        _host.Listeners.StreamOpened(clientId);
        try
        {
            using var subscription = _host.Audio.Subscribe(profile.Quality);
            await context.Response.StartAsync(stop);
            await foreach (var data in subscription.Reader.ReadAllAsync(stop))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(StreamWriteTimeout);
                await context.Response.Body.WriteAsync(data, timeout.Token);
                await context.Response.Body.FlushAsync(timeout.Token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            context.Abort();
        }
        finally
        {
            _host.Listeners.StreamClosed(clientId);
            _host.Listeners.ClientLost -= OnLost;
        }
    }

    private ConnectionLifetime Lifetime(HttpContext context) => new(_host.Devices, Device(context).Id, context.RequestAborted, _closing.Token);

    /// <summary>Each open page has its own id, so the same phone can have two.</summary>
    private static string ClientId(HttpContext context)
    {
        var id = context.Request.Query["client"].ToString();
        return $"{Device(context).Id}:{(id.Length is > 0 and <= 40 ? id : "default")}";
    }

    private IResult ServeCover(HttpContext context, string key)
    {
        if (_host.Covers.Get(key) is not { } image)
        {
            return Results.NotFound();
        }
        context.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        return Results.Bytes(image.Data, image.ContentType);
    }

    private async Task<IResult> ExecuteAsync(string command, CommandRequest? request)
    {
        if (MediaCommand.Parse(command, request?.Value) is not { } parsed)
        {
            return Results.BadRequest();
        }
        await _host.Media.ExecuteAsync(parsed);
        return Results.NoContent();
    }

    private IResult SelectSession(SelectRequest request)
    {
        _host.MediaSessions?.SelectSession(request.Id);
        return Results.NoContent();
    }

    private sealed record PairRequest(string? Token, string? Code, string? Name);

    private sealed record CommandRequest(double? Value);

    private sealed record SelectRequest(string? Id);

    private sealed record LibraryRequest(string? List, string? Track, bool? Liked);
}
