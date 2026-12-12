using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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
    private bool _hasLibrary;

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

    /// <summary>Requests about the library, as they came.</summary>
    public ConcurrentQueue<JsonElement> LibraryAsks { get; } = new();

    /// <summary>When true it answers requests about the library with an error.</summary>
    public bool RefusesLibrary { get; set; }

    /// <summary>Songs that are liked.</summary>
    public HashSet<string> Liked { get; } = ["track:2"];

    /// <summary>Songs put in the queue.</summary>
    public ConcurrentQueue<string> Queued { get; } = new();

    /// <summary>Songs added to lists, as "list track".</summary>
    public ConcurrentQueue<string> Added { get; } = new();

    /// <summary>Address of the picture of the list "Road Trip".</summary>
    public string? ListImage { get; set; }

    private static readonly (string Id, string Title, string Artist)[] Songs =
    [
        ("track:1", "Night Train Home", "The Quiet Platforms"),
        ("track:2", "Salt on the Window", "Marea Baja"),
        ("track:3", "Paper Lanterns", "Ida Solberg"),
    ];

    /// <param name="library">It also answers about its library.</param>
    public static async Task<FakeWnpPlayer> ConnectAsync(int port, string name = "Test player", bool library = false)
    {
        var player = new FakeWnpPlayer(name) { _hasLibrary = library };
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
            if (_hasLibrary)
            {
                await SendRawAsync("LIBRARY 1");
            }
        }
        else if (message.StartsWith("LIBRARY_ASK ", StringComparison.Ordinal))
        {
            await AnswerAsync(JsonDocument.Parse(message["LIBRARY_ASK ".Length..]).RootElement.Clone());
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

    private async Task AnswerAsync(JsonElement ask)
    {
        LibraryAsks.Enqueue(ask);
        var answer = new JsonObject { ["id"] = ask.GetProperty("id").GetString() };
        if (RefusesLibrary)
        {
            answer["error"] = "Not now";
            await SendRawAsync($"LIBRARY_RESULT {answer.ToJsonString()}");
            return;
        }
        string? Arg(string name) => ask.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        JsonArray Tracks(IEnumerable<(string Id, string Title, string Artist)> songs) =>
            [.. songs.Select(s => new JsonObject { ["id"] = s.Id, ["title"] = s.Title, ["artist"] = s.Artist, ["duration"] = 200, ["liked"] = Liked.Contains(s.Id) })];

        switch (ask.GetProperty("op").GetString())
        {
            case "lists":
                answer["items"] = new JsonArray(
                    new JsonObject { ["id"] = "list:liked", ["name"] = "Liked songs", ["count"] = Liked.Count, ["editable"] = false },
                    new JsonObject { ["id"] = "list:1", ["name"] = "Road Trip", ["image"] = ListImage, ["count"] = Songs.Length, ["editable"] = true });
                break;
            case "tracks":
                var offset = ask.GetProperty("offset").GetInt32();
                answer["name"] = "Road Trip";
                answer["total"] = Songs.Length;
                answer["items"] = Tracks(Songs.Skip(offset));
                break;
            case "search":
                answer["items"] = Tracks(Songs.Where(s => s.Title.Contains(Arg("query")!, StringComparison.OrdinalIgnoreCase)));
                break;
            case "play":
                var song = Songs.FirstOrDefault(s => s.Id == Arg("track"));
                _state["TITLE"] = (song.Title ?? Songs[0].Title);
                _state["STATE"] = "PLAYING";
                break;
            case "queue":
                Queued.Enqueue(Arg("track")!);
                break;
            case "add":
                Added.Enqueue($"{Arg("list")} {Arg("track")}");
                break;
            case "now":
                var now = Songs.FirstOrDefault(s => s.Title == _state["TITLE"]);
                answer["item"] = now.Id is null ? null : Tracks([now])[0]!.DeepClone();
                break;
            case "like":
                var track = Arg("track")!;
                if (ask.GetProperty("liked").GetBoolean())
                {
                    Liked.Add(track);
                }
                else
                {
                    Liked.Remove(track);
                }
                answer["liked"] = Liked.Contains(track);
                break;
        }
        await SendRawAsync($"LIBRARY_RESULT {answer.ToJsonString()}");
        await SendChangesAsync();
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
