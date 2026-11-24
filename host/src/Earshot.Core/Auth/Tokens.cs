using System.Security.Cryptography;
using System.Text;

namespace Earshot.Core.Auth;

/// <summary>Random secrets and their hashes.</summary>
public static class Tokens
{
    /// <summary>A new 256-bit random token, safe to use in URLs and cookies.</summary>
    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>
    /// SHA-256 of a token. A slow password hash is not needed: the tokens are random 256-bit values,
    /// so they cannot be guessed from the hash.
    /// </summary>
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Compares two strings without leaking, through timing, how much of them matches.</summary>
    public static bool AreEqual(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
