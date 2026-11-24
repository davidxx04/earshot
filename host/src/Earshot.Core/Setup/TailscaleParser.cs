using System.Text.Json;
using System.Text.RegularExpressions;

namespace Earshot.Core.Setup;

/// <param name="Installed">The program is on this PC.</param>
/// <param name="SignedIn">It is running and connected to a tailnet.</param>
/// <param name="DnsName">MagicDNS name of this PC, without the final dot.</param>
/// <param name="HttpsEnabled">The tailnet can issue certificates for this PC.</param>
public sealed record TailscaleStatus(bool Installed, bool SignedIn, string? DnsName, bool HttpsEnabled)
{
    public static readonly TailscaleStatus NotInstalled = new(false, false, null, false);
}

/// <summary>Reads what the tailscale command line prints.</summary>
public static partial class TailscaleParser
{
    /// <summary>HTTPS ports tried for the route, in order.</summary>
    public static readonly int[] ServePorts = [443, 8443, 10000];

    /// <summary>Output of "tailscale status --json".</summary>
    public static TailscaleStatus ParseStatus(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var running = root.TryGetProperty("BackendState", out var state) && state.GetString() == "Running";
            var name = root.TryGetProperty("Self", out var self) && self.ValueKind == JsonValueKind.Object
                && self.TryGetProperty("DNSName", out var dns)
                ? dns.GetString()?.TrimEnd('.')
                : null;
            var https = root.TryGetProperty("CertDomains", out var domains) && domains.ValueKind == JsonValueKind.Array && domains.GetArrayLength() > 0;
            return new TailscaleStatus(true, running, string.IsNullOrEmpty(name) ? null : name, https);
        }
        catch (JsonException)
        {
            return new TailscaleStatus(true, false, null, false);
        }
    }

    /// <summary>Output of "tailscale serve status --json": which address each HTTPS port is a proxy to.</summary>
    public static IReadOnlyDictionary<int, string> ParseServe(string json)
    {
        var routes = new Dictionary<int, string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("Web", out var web) || web.ValueKind != JsonValueKind.Object)
            {
                return routes;
            }
            foreach (var site in web.EnumerateObject())
            {
                var port = int.TryParse(site.Name.Split(':')[^1], out var number) ? number : 443;
                var target = "";
                if (site.Value.TryGetProperty("Handlers", out var handlers) && handlers.TryGetProperty("/", out var rootHandler)
                    && rootHandler.TryGetProperty("Proxy", out var proxy))
                {
                    target = proxy.GetString() ?? "";
                }
                routes[port] = target;
            }
        }
        catch (JsonException)
        {
            // No routes: the command prints nothing or an explanation.
        }
        return routes;
    }

    /// <summary>The port whose route already points at Earshot, or null.</summary>
    public static int? FindRoute(IReadOnlyDictionary<int, string> routes, int localPort) => routes
        .Where(r => IsLocal(r.Value, localPort))
        .Select(r => (int?)r.Key)
        .FirstOrDefault();

    /// <summary>The first port without a route. Routes of other programs are never replaced.</summary>
    public static int? FirstFreePort(IReadOnlyDictionary<int, string> routes) => ServePorts
        .Where(p => !routes.ContainsKey(p))
        .Select(p => (int?)p)
        .FirstOrDefault();

    /// <summary>Link that Tailscale prints when something has to be enabled in its web console.</summary>
    public static string? FindConsentLink(string output)
    {
        var match = ConsentLink().Match(output);
        return match.Success ? match.Value : null;
    }

    private static bool IsLocal(string target, int port) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Port == port;

    [GeneratedRegex(@"https://login\.tailscale\.com/[^\s""]+")]
    private static partial Regex ConsentLink();
}
