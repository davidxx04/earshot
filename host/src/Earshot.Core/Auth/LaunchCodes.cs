namespace Earshot.Core.Auth;

/// <summary>
/// Codes that open the panel once. The address of the panel carries one of these, and the page trades it for the admin token,
/// so what the browser keeps (its history, the command line that started it) opens nothing afterwards.
/// </summary>
public sealed class LaunchCodes(TimeProvider clock)
{
    /// <summary>Long enough for a browser that starts from cold.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private const int MaxOpen = 20;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _open = [];

    public string Create()
    {
        lock (_lock)
        {
            Forget();
            if (_open.Count >= MaxOpen)
            {
                _open.Remove(_open.MinBy(code => code.Value).Key);
            }
            var code = Tokens.New();
            _open[Tokens.Hash(code)] = clock.GetUtcNow() + Lifetime;
            return code;
        }
    }

    /// <summary>True once for each code, and only before it expires.</summary>
    public bool Redeem(string? code)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 200)
        {
            return false;
        }
        lock (_lock)
        {
            Forget();
            return _open.Remove(Tokens.Hash(code));
        }
    }

    private void Forget()
    {
        var now = clock.GetUtcNow();
        foreach (var hash in _open.Where(code => code.Value <= now).Select(code => code.Key).ToList())
        {
            _open.Remove(hash);
        }
    }
}
