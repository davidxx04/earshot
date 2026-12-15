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

    /// <summary>The account the phone has to sign in with.</summary>
    public string? Account { get; init; }

    /// <summary>The other devices of the tailnet.</summary>
    public IReadOnlyList<TailscalePeer> Peers { get; init; } = [];
}

/// <param name="Online">It is connected to the tailnet.</param>
/// <param name="Active">There is traffic with it right now.</param>
/// <param name="Direct">That traffic does not go through a relay.</param>
/// <param name="Addresses">Its addresses inside the tailnet.</param>
public sealed record TailscalePeer(string Name, string Os, bool Online, bool Active, bool Direct, IReadOnlyList<string> Addresses)
{
    public bool IsPhone => Os.Equals("android", StringComparison.OrdinalIgnoreCase) || Os.Equals("ios", StringComparison.OrdinalIgnoreCase);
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
            var self = Property(root, "Self");
            var name = Text(self, "DNSName")?.TrimEnd('.');
            var owner = Property(self, "UserID");
            return new TailscaleStatus(
                Installed: true,
                SignedIn: Text(root, "BackendState") == "Running",
                DnsName: string.IsNullOrEmpty(name) ? null : name,
                HttpsEnabled: Property(root, "CertDomains") is { ValueKind: JsonValueKind.Array } domains && domains.GetArrayLength() > 0)
            {
                Account = owner.ValueKind == JsonValueKind.Number ? Text(Property(Property(root, "User"), owner.GetRawText()), "LoginName") : null,
                Peers = Property(root, "Peer") is { ValueKind: JsonValueKind.Object } peers
                    ? peers.EnumerateObject().Select(p => ParsePeer(p.Value)).ToList()
                    : [],
            };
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

    /// <summary>
    /// The HTTPS ports that Tailscale Funnel opens to the whole internet, from the same output as <see cref="ParseServe"/>
    /// ("AllowFunnel": {"pc.tailnet.ts.net:443": true}).
    /// </summary>
    public static IReadOnlySet<int> ParseFunnel(string json)
    {
        var ports = new HashSet<int>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("AllowFunnel", out var funnel) && funnel.ValueKind == JsonValueKind.Object)
            {
                foreach (var site in funnel.EnumerateObject().Where(site => site.Value.ValueKind == JsonValueKind.True))
                {
                    ports.Add(int.TryParse(site.Name.Split(':')[^1], out var number) ? number : 443);
                }
            }
        }
        catch (JsonException)
        {
            // Nothing is open.
        }
        return ports;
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

    private static TailscalePeer ParsePeer(JsonElement peer)
    {
        // Phones often say that they are called "localhost". The name in the tailnet is better.
        var dnsName = Text(peer, "DNSName")?.Split('.')[0];
        return new TailscalePeer(
            string.IsNullOrEmpty(dnsName) ? Text(peer, "HostName") ?? "" : dnsName,
            Text(peer, "OS") ?? "",
            IsTrue(peer, "Online"),
            IsTrue(peer, "Active"),
            !string.IsNullOrEmpty(Text(peer, "CurAddr")),
            Property(peer, "TailscaleIPs") is { ValueKind: JsonValueKind.Array } addresses
                ? addresses.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString()!).ToList()
                : []);
    }

    /// <summary>Undefined if it is not there.</summary>
    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static bool IsTrue(JsonElement element, string name) => Property(element, name).ValueKind == JsonValueKind.True;

    private static bool IsLocal(string target, int port) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Port == port;

    [GeneratedRegex(@"https://login\.tailscale\.com/[^\s""]+")]
    private static partial Regex ConsentLink();
}
