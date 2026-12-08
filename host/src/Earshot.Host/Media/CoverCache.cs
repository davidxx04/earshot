using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Earshot.Core.Media;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Media;

/// <summary>
/// Keeps the last covers in memory, identified by a hash of their content, and downloads the ones that a player
/// publishes as a URL. The phone only ever asks Earshot for them.
/// </summary>
public sealed class CoverCache : IDisposable
{
    private const int MaxRedirects = 3;

    private readonly Lock _lock = new();
    private readonly LinkedList<(string Key, CoverImage Image)> _images = [];
    private readonly Dictionary<string, string> _keyByUrl = [];
    private readonly HttpClient _http;
    private readonly ILogger<CoverCache> _logger;
    private readonly Func<IPAddress, bool> _isAddressAllowed;
    private readonly int _maxImages;

    /// <param name="logger">Log.</param>
    /// <param name="isAddressAllowed">Only for the tests, which serve covers from loopback.</param>
    /// <param name="maxImages">How many images are kept. The oldest go first.</param>
    public CoverCache(ILogger<CoverCache> logger, Func<IPAddress, bool>? isAddressAllowed = null, int maxImages = 30)
    {
        _logger = logger;
        _maxImages = maxImages;
        _isAddressAllowed = isAddressAllowed ?? CoverPolicy.IsPublicAddress;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = ConnectAsync,
        })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = CoverPolicy.MaxBytes,
        };
    }

    /// <summary>Stores an image and returns its key.</summary>
    public string Put(CoverImage image)
    {
        var key = Convert.ToHexString(SHA256.HashData(image.Data), 0, 12).ToLowerInvariant();
        lock (_lock)
        {
            if (_images.All(i => i.Key != key))
            {
                _images.AddFirst((key, image));
                if (_images.Count > _maxImages)
                {
                    _images.RemoveLast();
                }
            }
        }
        return key;
    }

    public CoverImage? Get(string key)
    {
        lock (_lock)
        {
            return _images.FirstOrDefault(i => i.Key == key).Image;
        }
    }

    /// <summary>Key of an image that was already downloaded from a URL, or null.</summary>
    public string? KeyOf(string? url)
    {
        lock (_lock)
        {
            return url is not null && _keyByUrl.TryGetValue(url, out var key) && _images.Any(i => i.Key == key) ? key : null;
        }
    }

    /// <summary>Downloads an image. Returns its key, or null if it is not available or not allowed.</summary>
    public async Task<string?> DownloadAsync(string url)
    {
        if (KeyOf(url) is { } known)
        {
            return known;
        }
        try
        {
            var image = await FetchAsync(url);
            if (image is null)
            {
                return null;
            }
            var key = Put(image);
            lock (_lock)
            {
                if (_keyByUrl.Count > 200)
                {
                    _keyByUrl.Clear();
                }
                _keyByUrl[url] = key;
            }
            return key;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogInformation("Cover not available: {Message}", e.Message);
            return null;
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<CoverImage?> FetchAsync(string url)
    {
        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            if (!CoverPolicy.IsUrlAllowed(url, out var uri))
            {
                return null;
            }
            using var response = await _http.GetAsync(uri);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                url = new Uri(uri, location).ToString();
                continue;
            }
            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || !CoverPolicy.IsContentTypeAllowed(contentType))
            {
                return null;
            }
            return new CoverImage(await response.Content.ReadAsByteArrayAsync(), contentType!);
        }
        return null;
    }

    /// <summary>Connects only to allowed addresses. Checking here, and not before, also covers DNS tricks.</summary>
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel);
        var address = addresses.FirstOrDefault(_isAddressAllowed)
            ?? throw new HttpRequestException("The address of the cover is not on the public internet");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
