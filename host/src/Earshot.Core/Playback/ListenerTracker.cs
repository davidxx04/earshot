namespace Earshot.Core.Playback;

/// <summary>
/// Knows which phones are listening right now. A phone counts as a listener while it has an audio stream open, or while
/// its WebSocket is alive and it says it wants to listen (so a short stream reconnection does not count as a loss).
/// Dead connections are detected by the WebSocket keep-alive, which closes the socket; the host then closes the
/// streams of that client too, because a dead TCP stream can look open for minutes.
/// </summary>
public sealed class ListenerTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Client> _clients = [];

    /// <summary>Raised when the number of listeners changes.</summary>
    public event Action<int>? CountChanged;

    /// <summary>Raised when a client has no WebSocket left, so its streams can be closed.</summary>
    public event Action<string>? ClientLost;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _clients.Values.Count(c => c.IsListening);
            }
        }
    }

    public void StreamOpened(string clientId) => Change(clientId, c => c.Streams++);

    public void StreamClosed(string clientId) => Change(clientId, c => c.Streams--);

    public void SocketOpened(string clientId) => Change(clientId, c => c.Sockets++);

    public void SocketClosed(string clientId)
    {
        var isLast = false;
        Change(clientId, c =>
        {
            c.Sockets--;
            isLast = c.Sockets == 0;
            if (isLast)
            {
                c.WantsToListen = false;
            }
        });
        // After changing network, the old socket dies later than the new one opens. The new streams are healthy.
        if (isLast)
        {
            ClientLost?.Invoke(clientId);
        }
    }

    /// <summary>The phone says whether it wants audio. It keeps saying yes while it reconnects.</summary>
    public void SetWantsToListen(string clientId, bool value) => Change(clientId, c => c.WantsToListen = value);

    private void Change(string clientId, Action<Client> change)
    {
        int before, after;
        lock (_lock)
        {
            before = _clients.Values.Count(c => c.IsListening);
            if (!_clients.TryGetValue(clientId, out var client))
            {
                _clients[clientId] = client = new Client();
            }
            change(client);
            if (client is { Streams: 0, Sockets: 0 })
            {
                _clients.Remove(clientId);
            }
            after = _clients.Values.Count(c => c.IsListening);
        }
        if (before != after)
        {
            CountChanged?.Invoke(after);
        }
    }

    private sealed class Client
    {
        public int Streams;
        public int Sockets;
        public bool WantsToListen;

        public bool IsListening => Streams > 0 || (Sockets > 0 && WantsToListen);
    }
}
