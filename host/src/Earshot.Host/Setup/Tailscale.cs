using Earshot.Core.Config;
using Earshot.Core.Setup;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Setup;

/// <summary>
/// Talks to the Tailscale command line. Only "serve" is used, which publishes inside the tailnet. The variant that
/// publishes on the internet is never used.
/// </summary>
public sealed class Tailscale(ICommandRunner commands, ConfigStore config, ILogger<Tailscale> logger, Func<string?>? findExe = null)
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);
    private TailscaleStatus _last = TailscaleStatus.NotInstalled;

    /// <summary>
    /// MagicDNS name of this PC. The last known one is kept while Tailscale is starting or does not answer, so the phones are not
    /// rejected meanwhile.
    /// </summary>
    public string? DnsName { get; private set; }

    public TailscaleStatus LastStatus => _last;

    public string? FindExe() => findExe is null ? FindInstalledExe() : findExe();

    public async Task<TailscaleStatus> ReadStatusAsync()
    {
        if (FindExe() is not { } exe)
        {
            return _last = TailscaleStatus.NotInstalled;
        }
        var result = await commands.RunAsync(exe, ["status", "--json"], Short);
        _last = TailscaleParser.ParseStatus(result.Output);
        DnsName = _last.DnsName ?? DnsName;
        return _last;
    }

    /// <summary>The HTTPS port that already leads to Earshot, or null.</summary>
    public async Task<int?> FindRouteAsync(int localPort) => TailscaleParser.FindRoute(await ReadRoutesAsync(), localPort);

    /// <summary>Creates the route from the tailnet to the public port of Earshot.</summary>
    public async Task<SetupOutcome> CreateRouteAsync(int localPort)
    {
        if (FindExe() is not { } exe)
        {
            return SetupOutcome.Failed("Tailscale is not installed");
        }
        var routes = await ReadRoutesAsync();
        if (TailscaleParser.FindRoute(routes, localPort) is not null)
        {
            return SetupOutcome.Done("The route already exists");
        }
        if (TailscaleParser.FirstFreePort(routes) is not { } port)
        {
            return SetupOutcome.Failed("All the HTTPS ports of Tailscale Serve are already used by other programs");
        }

        // If something is not enabled in the tailnet, the command prints a link and waits. No need to wait with it.
        var result = await commands.RunAsync(
            exe, ["serve", "--bg", $"--https={port}", $"http://127.0.0.1:{localPort}"], TimeSpan.FromSeconds(60),
            stopWhen: output => TailscaleParser.FindConsentLink(output) is not null);
        if (TailscaleParser.FindConsentLink(result.Output) is { } link)
        {
            return SetupOutcome.NeedsUser("Tailscale needs you to enable HTTPS and Serve. Open the link, accept, and try again.", link);
        }
        if (!result.Ok)
        {
            return SetupOutcome.Failed(result.Output.Trim());
        }
        config.Update(c =>
        {
            c.Setup.ServeRouteCreated = true;
            c.Setup.ServeHttpsPort = port;
        });
        logger.LogInformation("Tailscale route created on port {Port}", port);
        return SetupOutcome.Done($"Route created on HTTPS port {port}");
    }

    /// <summary>Removes the route, only if Earshot created it and it still leads to Earshot. False if it could not.</summary>
    public async Task<bool> RemoveRouteAsync(int localPort)
    {
        var (created, port) = config.Read(c => (c.Setup.ServeRouteCreated, c.Setup.ServeHttpsPort));
        if (!created)
        {
            return true;
        }
        if (FindExe() is not { } exe)
        {
            return false;
        }
        if (TailscaleParser.FindRoute(await ReadRoutesAsync(), localPort) == port)
        {
            var result = await commands.RunAsync(exe, ["serve", $"--https={port}", "off"], Short);
            if (!result.Ok)
            {
                logger.LogWarning("The Tailscale route could not be removed: {Output}", result.Output.Trim());
                return false;
            }
        }
        config.Update(c => c.Setup.ServeRouteCreated = false);
        return true;
    }

    /// <summary>Address the phone uses, or null if Tailscale is not ready.</summary>
    public string? PublicUrl(int httpsPort) => DnsName is { } name ? $"https://{name}{(httpsPort == 443 ? "" : $":{httpsPort}")}" : null;

    private async Task<IReadOnlyDictionary<int, string>> ReadRoutesAsync()
    {
        if (FindExe() is not { } exe)
        {
            return new Dictionary<int, string>();
        }
        var result = await commands.RunAsync(exe, ["serve", "status", "--json"], Short);
        return TailscaleParser.ParseServe(result.Output);
    }

    private static string? FindInstalledExe()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(folder => Path.Combine(folder.Trim('"', ' '), "tailscale.exe")),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }
}
