using System.Net;
using Earshot.Core.Auth;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Core.Setup;
using Earshot.Host.Infrastructure;
using Earshot.Host.Setup;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using QRCoder;

namespace Earshot.Host.Web;

/// <summary>
/// The settings panel and the API that the MCP server uses. It has its own port, which Tailscale never points at, only
/// listens on loopback, and needs a token that is in a file only this Windows user can read.
/// </summary>
public sealed class AdminServer : IAsyncDisposable
{
    /// <summary>Where the phone gets Tailscale from.</summary>
    private const string TailscaleAppUrl = "https://play.google.com/store/apps/details?id=com.tailscale.ipn";

    private readonly HostApp _host;
    private readonly ILogger<AdminServer> _logger;
    private readonly WebApplication _app;
    private readonly EmbeddedWeb _web = new("admin");
    private readonly LaunchCodes _launches;

    public AdminServer(HostApp host, int port)
    {
        _host = host;
        _logger = host.Loggers.CreateLogger<AdminServer>();
        Token = LoadToken();
        _launches = new LaunchCodes(host.Clock);
        _app = WebServer.Create(IPAddress.Loopback, port, host.Loggers);
        _app.Use(GuardAsync);
        _app.UseRouting();
        _app.UseEndpoints(_ => { });
        MapEndpoints();
        _app.MapFallback("{*path}", ServePanelAsync);
    }

    private const string LaunchPath = "/api/launch";

    public string Token { get; }

    /// <summary>What the address of the panel carries instead of the token: it opens the panel once, for two minutes.</summary>
    public string CreateLaunchCode() => _launches.Create();

    public int Port => WebServer.PortOf(_app);

    public Task StartAsync() => _app.StartAsync();

    public async ValueTask DisposeAsync() => await WebServer.StopAsync(_app);

    private string LoadToken()
    {
        var path = _host.Paths.AdminToken;
        if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 30 } saved)
        {
            return saved;
        }
        Directory.CreateDirectory(_host.Paths.Data);
        var token = Tokens.New();
        File.WriteAllText(path, token);
        return token;
    }

    private async Task GuardAsync(HttpContext context, RequestDelegate next)
    {
        WebServer.SetSecurityHeaders(context);
        var request = context.Request;
        if (!RequestPolicy.IsHostAllowed(request.Host.Host, [])
            || !RequestPolicy.IsOriginAllowed(request.Headers.Origin, request.Host.Value, required: false))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (request.Path.StartsWithSegments("/api") && request.Path != LaunchPath)
        {
            // A header, and not a cookie, so no other page can make the browser send it.
            var header = request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal) || !Tokens.AreEqual(header["Bearer ".Length..], Token))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
        }
        await next(context);
    }

    private void MapEndpoints()
    {
        // The page trades the code of its address for the token. The token itself is also taken, for the tests and by hand.
        _app.MapPost(LaunchPath, (LaunchRequest request) =>
            _launches.Redeem(request.Code) || (request.Code is { } code && Tokens.AreEqual(code, Token))
                ? Results.Json(new { token = Token })
                : Results.StatusCode(StatusCodes.Status403Forbidden));
        // For a second Earshot.exe, which opens the panel of the one that is running.
        _app.MapPost("/api/launch/new", () => Results.Json(new { code = _launches.Create() }));
        _app.MapGet("/api/status", StatusAsync);
        _app.MapGet("/api/config", () => Results.Json(ReadConfig()));
        _app.MapPut("/api/config", SaveConfig);
        _app.MapGet("/api/devices", () => Results.Json(_host.Devices.List().Select(d => new { d.Id, d.Name, d.PairedAt, d.LastSeen })));
        _app.MapDelete("/api/devices/{id}", (string id) => _host.Devices.Revoke(id) ? Results.NoContent() : Results.NotFound());
        _app.MapPost("/api/pairing/link", CreateLinkAsync);
        _app.MapPost("/api/pairing/code", CreateCode);
        _app.MapGet("/api/pairing/tailscale", () => Results.Json(new { url = TailscaleAppUrl, svg = Qr(TailscaleAppUrl) }));
        _app.MapGet("/api/windows", () => Results.Json(_host.RemoteView.ListWindows().Select(w => new { w.ProcessName, w.Title }).DistinctBy(w => w.ProcessName)));
        _app.MapGet("/api/setup", () => Results.Json(new { running = _host.Setup.IsRunning, steps = _host.Setup.Status }, WebServer.Json));
        _app.MapPost("/api/setup/check", async () =>
        {
            await _host.Setup.CheckAsync();
            return Results.NoContent();
        });
        _app.MapPost("/api/setup/run", RunSetup);
        _app.MapPost("/api/setup/dry-run", async () => Results.Json(await _host.Setup.DryRunAsync()));
        _app.MapPost("/api/setup/finish", () =>
        {
            _host.Config.Update(c => c.Setup.Completed = true);
            return Results.NoContent();
        });
        _app.MapPost("/api/setup/undo", UndoAsync);
        _app.MapPost("/api/system/restart", RestartAsync);
        _app.MapPost("/api/streaming/{state}", SetStreaming);
        _app.MapGet("/api/updates", () => Results.Json(_host.Updates.Status, WebServer.Json));
        _app.MapPost("/api/updates/check", async () => Results.Json(await _host.Updates.CheckNowAsync(), WebServer.Json));
        _app.MapPost("/api/extension/install", InstallExtension);
        _app.MapGet("/api/media/sessions", () => Results.Json(_host.MediaSessions?.Sessions ?? [], WebServer.Json));
        _app.MapPost("/api/media/select", (SelectRequest request) =>
        {
            _host.MediaSessions?.SelectSession(request.Id);
            return Results.NoContent();
        });
        _app.MapPost("/api/media/{command}", ExecuteAsync);
    }

    private async Task ServePanelAsync(HttpContext context)
    {
        if (!await _web.TryServeAsync(context, "/"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
    }

    private async Task<IResult> StatusAsync()
    {
        var tailscale = await _host.Tailscale.ReadStatusAsync();
        var route = tailscale.SignedIn ? await _host.Tailscale.FindRouteAsync(_host.PublicPort) : null;
        var funnel = route is { } open && await _host.Tailscale.IsFunnelOpenAsync(open);
        return Results.Json(new
        {
            version = typeof(AdminServer).Assembly.GetName().Version?.ToString(3),
            hostName = Environment.MachineName,
            safe = _host.Options.Safe,
            listeners = _host.Listeners.Count,
            remoteView = _host.RemoteView.IsActive,
            streamingPaused = _host.Audio.Paused,
            setupCompleted = _host.Config.Read(c => c.Setup.Completed),
            ports = new { @public = _host.PublicPort, admin = _host.AdminPort, bridge = _host.BridgePort },
            audio = new { source = _host.Audio.SourceDescription, cable = _host.Output.HasCable, error = _host.Audio.Error },
            ffmpeg = _host.Ffmpeg.Find(),
            encoder = _host.RemoteView.EncoderName,
            bridge = new { error = _host.BridgeError, connected = _host.BridgeHasPlayer },
            extension = _host.Extension.Status,
            tailscale = new
            {
                tailscale.Installed,
                tailscale.SignedIn,
                tailscale.DnsName,
                tailscale.HttpsEnabled,
                route,
                funnel,
                tailscale.Account,
                phones = tailscale.Peers.Where(p => p.IsPhone).Select(p => new { p.Name, p.Online }),
            },
            devices = _host.Devices.List().Count,
            startWithWindows = _host.System.Startup.IsEnabled,
            restartPending = _host.RestartPending,
            pausedByEarshot = _host.Playback.PausedByEarshot,
            media = _host.Media.Current,
        }, WebServer.Json);
    }

    private PanelConfig ReadConfig() => _host.Config.Read(c => new PanelConfig(
        c.Audio.SwitchOutput, c.Audio.AutoLevel, c.Audio.FfmpegPath, c.Playback.AutoPause, c.Playback.GraceSeconds, c.Playback.ResumeWindowHours,
        c.Power.PreventSleep, c.Power.KeepDisplayOn, c.Remote.TargetProcess, _host.System.Startup.IsEnabled, c.Updates.Automatic));

    private IResult SaveConfig(PanelConfig panel)
    {
        if (panel.GraceSeconds is < 5 or > 600 || panel.ResumeWindowHours is < 0 or > 48 || !IsLocalProgram(panel.FfmpegPath))
        {
            return Results.BadRequest();
        }
        _host.Config.Update(c =>
        {
            c.Audio.SwitchOutput = panel.SwitchOutput;
            c.Audio.AutoLevel = panel.AutoLevel;
            c.Audio.FfmpegPath = string.IsNullOrWhiteSpace(panel.FfmpegPath) ? null : panel.FfmpegPath;
            c.Playback.AutoPause = panel.AutoPause;
            c.Playback.GraceSeconds = panel.GraceSeconds;
            c.Playback.ResumeWindowHours = panel.ResumeWindowHours;
            c.Power.PreventSleep = panel.PreventSleep;
            c.Power.KeepDisplayOn = panel.KeepDisplayOn;
            c.Remote.TargetProcess = string.IsNullOrWhiteSpace(panel.TargetProcess) ? null : panel.TargetProcess;
            c.Updates.Automatic = panel.AutoUpdate ?? c.Updates.Automatic;
        });
        if (_host.System.Startup.IsEnabled != panel.StartWithWindows)
        {
            _host.System.Startup.Set(panel.StartWithWindows);
        }
        return Results.Json(ReadConfig());
    }

    /// <summary>Empty, or a program on a disk of this PC: Earshot runs it, so never one from a shared folder of the network.</summary>
    private static bool IsLocalProgram(string? path) =>
        string.IsNullOrWhiteSpace(path)
        || (Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>The QR of the link a phone has to open.</summary>
    private async Task<IResult> CreateLinkAsync()
    {
        var status = await _host.Tailscale.ReadStatusAsync();
        var route = status.SignedIn ? await _host.Tailscale.FindRouteAsync(_host.PublicPort) : null;
        var baseUrl = route is { } port ? _host.Tailscale.PublicUrl(port) : null;
        var (token, expires) = _host.Pairing.CreateLink();
        // Without a route, the link only works on this PC, which is still useful to try the app.
        var url = $"{baseUrl ?? $"http://localhost:{_host.PublicPort}"}/pair#{token}";
        return Results.Json(new { url, svg = Qr(url, QRCodeGenerator.ECCLevel.H), expires, remote = baseUrl is not null });
    }

    /// <param name="level">How much of the picture can be missing. The panel draws the logo over the code of Earshot, so that one needs the most.</param>
    private static string Qr(string text, QRCodeGenerator.ECCLevel level = QRCodeGenerator.ECCLevel.M)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, level);
        return new SvgQRCode(data).GetGraphic(8, "#0b0d0f", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }

    private IResult CreateCode()
    {
        var (code, expires) = _host.Pairing.CreateCode();
        return Results.Json(new { code, expires });
    }

    private IResult RunSetup(RunSetupRequest request)
    {
        if (_host.Setup.IsRunning)
        {
            return Results.Conflict();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await (request.Step is { } step ? _host.Setup.RunOneAsync(step) : _host.Setup.RunAllAsync());
                foreach (var status in _host.Setup.Status)
                {
                    _logger.LogInformation("Setup {Step}: {State}. {Message}", status.Id, status.State, status.Message);
                }
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Setup failed");
            }
        });
        return Results.Accepted();
    }

    /// <summary>Puts the PC back as it was. Programs that were installed are left for the user to remove.</summary>
    /// <summary>When the audio driver needs it. Only when the user presses the button, and never in safe mode.</summary>
    private async Task<IResult> RestartAsync()
    {
        if (_host.Options.Safe)
        {
            return Results.Conflict();
        }
        _logger.LogInformation("Restarting Windows, asked from the panel");
        // By its full path, as every program Earshot starts: see SetupSteps.WingetInstallAsync.
        var result = await _host.System.Commands.RunAsync(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), ["/r", "/t", "0"], TimeSpan.FromSeconds(10));
        return result.Ok ? Results.NoContent() : Results.Problem(result.Output);
    }

    /// <summary>Only from the button of the panel: it changes another program and restarts it. Never in safe mode.</summary>
    private IResult InstallExtension()
    {
        if (_host.Options.Safe || !_host.Extension.Status.Available)
        {
            return Results.Conflict();
        }
        if (_host.Extension.Status.State == ExtensionState.Installing)
        {
            return Results.Accepted();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await _host.Extension.InstallAsync();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Installing the player extension failed");
            }
        });
        return Results.Accepted();
    }

    private async Task<IResult> UndoAsync()
    {
        var done = new List<string>();
        if (_host.System.Startup.IsEnabled)
        {
            _host.System.Startup.Set(false);
            done.Add("startup");
        }
        var routeRemoved = await _host.Tailscale.RemoveRouteAsync(_host.PublicPort);
        if (routeRemoved)
        {
            done.Add("route");
        }
        _host.Output.Restore();
        done.Add("output");
        _host.Devices.RevokeAll();
        done.Add("devices");
        _host.Config.Update(c => c.Setup.Completed = false);
        _logger.LogInformation("Setup undone: {Done}", string.Join(", ", done));
        return Results.Json(new { done, routeRemoved });
    }

    private IResult SetStreaming(string state)
    {
        if (state is not ("pause" or "resume"))
        {
            return Results.BadRequest();
        }
        _host.Audio.Paused = state == "pause";
        _host.State.Notify();
        return Results.NoContent();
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

    private sealed record PanelConfig(
        bool SwitchOutput, bool AutoLevel, string? FfmpegPath, bool AutoPause, int GraceSeconds, int ResumeWindowHours, bool PreventSleep, bool KeepDisplayOn,
        string? TargetProcess, bool StartWithWindows, bool? AutoUpdate = null);

    private sealed record RunSetupRequest(string? Step);

    private sealed record SelectRequest(string? Id);

    private sealed record LaunchRequest(string? Code);

    private sealed record CommandRequest(double? Value);
}
