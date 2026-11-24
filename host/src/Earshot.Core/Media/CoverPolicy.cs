using System.Net;
using System.Net.Sockets;

namespace Earshot.Core.Media;

/// <summary>
/// Rules for downloading a cover whose URL came from a player. They keep a fake player from using Earshot to
/// reach the PC itself or other machines on the local network.
/// </summary>
public static class CoverPolicy
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public static bool IsUrlAllowed(string? url, out Uri uri)
    {
        uri = null!;
        return url is not null
            && Uri.TryCreate(url, UriKind.Absolute, out uri!)
            && uri.Scheme is "http" or "https"
            && uri.UserInfo.Length == 0;
    }

    public static bool IsContentTypeAllowed(string? contentType) =>
        contentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif" or "image/avif";

    /// <summary>True only for addresses on the public internet.</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (IPAddress.IsLoopback(address))
        {
            return false;
        }
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                0 or 10 or 127 => false,
                100 => bytes[1] is < 64 or > 127, // carrier-grade NAT, also used by Tailscale
                169 => bytes[1] != 254,
                172 => bytes[1] is < 16 or > 31,
                192 => bytes[1] != 168 && !(bytes[1] == 0 && bytes[2] == 0),
                >= 224 => false,
                _ => true,
            };
        }
        // Global unicast IPv6 is 2000::/3. Everything else is local, reserved or multicast.
        return (bytes[0] & 0xE0) == 0x20;
    }

    /// <summary>Guesses the type of an image from its first bytes. Null if it is not a known image.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]))
        {
            return "image/png";
        }
        if (data.StartsWith("GIF8"u8))
        {
            return "image/gif";
        }
        if (data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }
        if (data.StartsWith("BM"u8))
        {
            return "image/bmp";
        }
        return null;
    }
}
