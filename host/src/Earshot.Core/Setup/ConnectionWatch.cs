namespace Earshot.Core.Setup;

/// <summary>How the traffic between a phone and this PC travels.</summary>
public enum ConnectionKind
{
    Unknown,

    /// <summary>Straight from one to the other.</summary>
    Direct,

    /// <summary>Through a server of Tailscale, because the networks in between do not allow anything better. It is slower.</summary>
    Relayed,
}

/// <summary>
/// Knows how each phone is connected. Every connection starts through a relay and becomes direct a moment later, so it only
/// counts as relayed if it still is in the next look.
/// </summary>
public sealed class ConnectionWatch
{
    private const int LooksToBelieveRelay = 2;

    private readonly Lock _lock = new();
    private Dictionary<string, Reading> _readings = [];

    /// <summary>Takes the result of a new look. True if something changed.</summary>
    public bool Update(IReadOnlyList<TailscalePeer> peers)
    {
        lock (_lock)
        {
            var before = _readings;
            _readings = [];
            foreach (var peer in peers.Where(p => p is { Online: true, Active: true }))
            {
                var relayedLooks = peer.Direct ? 0 : before.GetValueOrDefault(Key(peer))?.RelayedLooks + 1 ?? 1;
                var kind = peer.Direct ? ConnectionKind.Direct
                    : relayedLooks >= LooksToBelieveRelay ? ConnectionKind.Relayed
                    : ConnectionKind.Unknown;
                var reading = new Reading(kind, relayedLooks);
                foreach (var address in peer.Addresses)
                {
                    _readings[address] = reading;
                }
            }
            return before.Keys.Union(_readings.Keys).Any(a => KindIn(before, a) != KindIn(_readings, a));
        }
    }

    /// <param name="address">Address of the phone inside the tailnet.</param>
    public ConnectionKind For(string? address)
    {
        lock (_lock)
        {
            return address is null ? ConnectionKind.Unknown : KindIn(_readings, address);
        }
    }

    private static ConnectionKind KindIn(Dictionary<string, Reading> readings, string address) =>
        readings.GetValueOrDefault(address)?.Kind ?? ConnectionKind.Unknown;

    private static string Key(TailscalePeer peer) => peer.Addresses.Count > 0 ? peer.Addresses[0] : "";

    private sealed record Reading(ConnectionKind Kind, int RelayedLooks);
}
