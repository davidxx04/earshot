namespace Earshot.Core.Auth;

/// <summary>
/// Decides which Host and Origin headers are acceptable. Checking Host stops DNS rebinding (a web page that
/// makes its own domain resolve to 127.0.0.1), and checking Origin stops other sites from using the API.
/// </summary>
public static class RequestPolicy
{
    private static readonly string[] Loopback = ["localhost", "127.0.0.1"];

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
}
