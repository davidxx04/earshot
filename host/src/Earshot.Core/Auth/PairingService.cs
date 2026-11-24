using System.Security.Cryptography;

namespace Earshot.Core.Auth;

/// <summary>
/// One-time secrets used to pair a phone: a long token inside the QR link, and a six digit code as the
/// alternative for when the camera is not an option. Both work once and expire.
/// </summary>
public sealed class PairingService(TimeProvider clock)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    public const int MaxCodeAttempts = 5;

    private readonly Lock _lock = new();
    private Secret? _link;
    private Secret? _code;
    private int _failedCodeAttempts;

    /// <summary>Creates a link token. The previous one stops working.</summary>
    public (string Token, DateTimeOffset Expires) CreateLink()
    {
        lock (_lock)
        {
            var token = Tokens.New();
            _link = new Secret(Tokens.Hash(token), clock.GetUtcNow() + LinkLifetime);
            return (token, _link.Expires);
        }
    }

    /// <summary>Creates a six digit code. The previous one stops working.</summary>
    public (string Code, DateTimeOffset Expires) CreateCode()
    {
        lock (_lock)
        {
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
            _code = new Secret(Tokens.Hash(code), clock.GetUtcNow() + CodeLifetime);
            _failedCodeAttempts = 0;
            return (code, _code.Expires);
        }
    }

    public bool RedeemLink(string token)
    {
        lock (_lock)
        {
            if (!Matches(_link, token))
            {
                return false;
            }
            _link = null;
            return true;
        }
    }

    public bool RedeemCode(string code)
    {
        lock (_lock)
        {
            if (_code is null)
            {
                return false;
            }
            if (Matches(_code, code))
            {
                _code = null;
                return true;
            }
            // Six digits can be brute-forced, so a handful of mistakes kills the code.
            if (++_failedCodeAttempts >= MaxCodeAttempts)
            {
                _code = null;
            }
            return false;
        }
    }

    private bool Matches(Secret? secret, string value) =>
        secret is not null && clock.GetUtcNow() < secret.Expires && Tokens.AreEqual(secret.Hash, Tokens.Hash(value));

    private sealed record Secret(string Hash, DateTimeOffset Expires);
}
