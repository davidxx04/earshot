using System.Net;

namespace Earshot.Core.Auth;

/// <summary>
/// Decides which Host and Origin headers are acceptable. Checking Host stops DNS rebinding (a web page that
/// makes its own domain resolve to 127.0.0.1), and checking Origin stops other sites from using the API.
/// </summary>
public static class RequestPolicy
{
    private static readonly string[] Loopback = ["localhost", "127.0.0.1"];

    /// <summary>The addresses Tailscale gives to the devices of a tailnet.</summary>
    private static readonly IPNetwork[] Tailnet = [IPNetwork.Parse("100.64.0.0/10"), IPNetwork.Parse("fd7a:115c:a1e0::/48")];

    /// <param name="host">Host header without the port.</param>
    /// <param name="allowedHosts">Names accepted besides loopback.</param>
    public static bool IsHostAllowed(string? host, IEnumerable<string> allowedHosts)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }
        var name = host.TrimEnd('.');
        return Loopback.Contains(name, StringComparer.OrdinalIgnoreCase)
            || allowedHosts.Any(h => string.Equals(h.TrimEnd('.'), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Origin must be the very host the request was sent to.</summary>
    /// <param name="origin">Origin header. Absent on same-origin GET requests and non-browser clients.</param>
    /// <param name="hostHeader">Host header, port included.</param>
    /// <param name="required">True for WebSockets and for anything that changes state.</param>
    public static bool IsOriginAllowed(string? origin, string? hostHeader, bool required)
    {
        if (string.IsNullOrEmpty(origin))
        {
            return !required;
        }
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && string.Equals(uri.Authority, hostHeader, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Sec-Fetch-Site, which browsers send with every request: the API only answers the app itself. The other devices of the
    /// tailnet have names under the same domain, so for the browser they are the same site and get the cookie, and a GET (an
    /// audio tag, say) has no Origin to check.
    /// </summary>
    /// <param name="fetchSite">Absent on clients that are not browsers.</param>
    public static bool IsFetchSiteAllowed(string? fetchSite) => string.IsNullOrEmpty(fetchSite) || fetchSite == "same-origin";

    /// <summary>
    /// Where Tailscale Serve says the request comes from (the last address of X-Forwarded-For) must be in the tailnet. A
    /// request through Funnel comes from the internet, so it is refused even if somebody opens a Funnel to Earshot.
    /// </summary>
    /// <param name="forwardedFor">Absent when the request does not come through Tailscale, which only happens on this PC.</param>
    public static bool IsForwardedFromTailnet(string? forwardedFor)
    {
        if (string.IsNullOrWhiteSpace(forwardedFor))
        {
            return true;
        }
        if (!IPAddress.TryParse(forwardedFor.Split(',')[^1].Trim(), out var address))
        {
            return false;
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        return IPAddress.IsLoopback(address) || Tailnet.Any(network => network.Contains(address));
    }
}
