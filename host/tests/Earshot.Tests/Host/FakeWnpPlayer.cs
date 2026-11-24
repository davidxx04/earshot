using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;

namespace Earshot.Tests.Host;

/// <summary>
/// A player that speaks WebNowPlaying, written to behave as the real integrations do: it waits for the handshake, sends only
/// the keys that changed, and answers to the orders at once, optimistically.
/// </summary>
public sealed class FakeWnpPlayer : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly Dictionary<string, string> _sent = [];
    private readonly Dictionary<string, string> _state;
    private Task _loop = Task.CompletedTask;
    private string? _revision;

    private FakeWnpPlayer(string name) => _state = new Dictionary<string, string>
    {
        ["PLAYER"] = name,
        ["STATE"] = "PAUSED",
        ["TITLE"] = "Night Train Home",
        ["ARTIST"] = "The Quiet Platforms",
        ["ALBUM"] = "Last Departure",
        ["COVER"] = "",
        ["DURATION"] = "3:20",
        ["POSITION"] = "0:10",
        ["VOLUME"] = "80",
        ["RATING"] = "0",
        ["REPEAT"] = "NONE",
        ["SHUFFLE"] = "false",
    };

    /// <summary>Orders received, as they came.</summary>
    public ConcurrentQueue<string> Orders { get; } = new();

    /// <summary>When true it receives orders but does not obey them.</summary>
    public bool Stubborn { get; set; }

    public static async Task<FakeWnpPlayer> ConnectAsync(int port, string name = "Test player")
    {
        var player = new FakeWnpPlayer(name);
        await player._socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None);
        player._loop = Task.Run(player.ReceiveAsync);
        return player;
    }

    public string this[string key] => _state[key];

    /// <summary>Changes something inside the player and tells Earshot.</summary>
    public async Task SetAsync(string key, string value)
    {
        _state[key] = value;
        await SendChangesAsync();
    }

    public Task SendRawAsync(string message) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
        await Task.WhenAny(_loop, Task.Delay(1000));
        _socket.Dispose();
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var result = await _socket.ReceiveAsync(buffer, CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                await OnMessageAsync(Encoding.UTF8.GetString(buffer, 0, result.Count));
            }
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed.
        }
    }

    private async Task OnMessageAsync(string message)
    {
        if (_revision is null)
        {
            Assert.StartsWith("ADAPTER_VERSION ", message);
            _revision = message.Split(';')[1].Split(' ')[1];
            Assert.Equal("1", _revision);
        }
        else
        {
            Orders.Enqueue(message);
            if (!Stubborn)
            {
                Obey(message);
            }
        }
        await SendChangesAsync();
    }

    private void Obey(string message)
    {
        var parts = message.Split(' ');
        switch (parts[0])
        {
            case "TOGGLE_PLAYING":
                _state["STATE"] = _state["STATE"] == "PLAYING" ? "PAUSED" : "PLAYING";
                break;
            case "NEXT":
                _state["TITLE"] = "Salt on the Window";
                _state["RATING"] = "0";
                break;
            case "PREVIOUS":
                _state["TITLE"] = "Night Train Home";
                break;
            case "SET_POSITION":
                var fraction = double.Parse(parts[1].Split(':')[1].Replace(',', '.'), CultureInfo.InvariantCulture);
                var seconds = (int)(fraction * 200);
                _state["POSITION"] = $"{seconds / 60}:{seconds % 60:00}";
                break;
            case "SET_VOLUME":
                _state["VOLUME"] = parts[1];
                break;
            case "TOGGLE_REPEAT":
                _state["REPEAT"] = _state["REPEAT"] switch { "NONE" => "ALL", "ALL" => "ONE", _ => "NONE" };
                break;
            case "TOGGLE_SHUFFLE":
                _state["SHUFFLE"] = _state["SHUFFLE"] == "true" ? "false" : "true";
                break;
            case "TOGGLE_THUMBS_UP":
                _state["RATING"] = _state["RATING"] == "5" ? "0" : "5";
                break;
        }
    }

    private async Task SendChangesAsync()
    {
        foreach (var (key, value) in _state.ToList())
        {
            if (!_sent.TryGetValue(key, out var sent) || sent != value)
            {
                _sent[key] = value;
                await SendRawAsync($"{key} {value}");
            }
        }
    }
}
