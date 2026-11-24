using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using Earshot.Core.Media;
using Earshot.Host.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Earshot.Tests.Host;

public sealed class PlayerBridgeTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private FakeWnpPlayer _player = null!;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync(bridge: true);
        Assert.NotEqual(8974, _host.App.BridgePort);
        _player = await FakeWnpPlayer.ConnectAsync(_host.App.BridgePort!.Value);
        await TestHost.EventuallyAsync(() => Current is { Source: "bridge", Shuffle: not null }, "player connected");
    }

    public async Task DisposeAsync()
    {
        await _player.DisposeAsync();
        await _host.DisposeAsync();
    }

    private MediaSnapshot Current => _host.App.Media.Current;

    [Fact]
    public void Shows_everything_the_player_says()
    {
        Assert.Equal("Test player", Current.AppName);
        Assert.Equal("Night Train Home", Current.Title);
        Assert.Equal("The Quiet Platforms", Current.Artist);
        Assert.Equal("Last Departure", Current.Album);
        Assert.Equal(PlaybackState.Paused, Current.State);
        Assert.Equal(200, Current.DurationSeconds);
        Assert.Equal(10, Current.PositionSeconds);
        Assert.Equal(80, Current.Volume);
        Assert.False(Current.Liked);
        Assert.Equal(RepeatMode.None, Current.Repeat);
        Assert.False(Current.Shuffle);
        Assert.True(Current.Can.Like);
    }

    [Theory]
    [InlineData("next", null, "NEXT")]
    [InlineData("previous", null, "PREVIOUS")]
    [InlineData("toggle", null, "TOGGLE_PLAYING")]
    [InlineData("play", null, "TOGGLE_PLAYING")]
    [InlineData("seek", 50.0, "SET_POSITION 50:0.25")]
    [InlineData("volume", 35.0, "SET_VOLUME 35")]
    [InlineData("shuffle", null, "TOGGLE_SHUFFLE")]
    [InlineData("repeat", null, "TOGGLE_REPEAT")]
    [InlineData("like", null, "TOGGLE_THUMBS_UP")]
    public async Task Every_order_of_the_phone_reaches_the_player(string command, double? value, string order)
    {
        using var phone = _host.CreatePhone();
        var response = await phone.PostAsJsonAsync($"/api/media/{command}", new { value });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await TestHost.EventuallyAsync(() => _player.Orders.Contains(order), order);
        Assert.Empty(_host.Media.Commands); // the fallback receives nothing while a player is connected
    }

    [Fact]
    public async Task Like_goes_and_comes_back()
    {
        await _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.ToggleLike));
        await TestHost.EventuallyAsync(() => Current.Liked == true, "liked");
        Assert.Equal("5", _player["RATING"]);

        await _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.ToggleLike));
        await TestHost.EventuallyAsync(() => Current.Liked == false, "not liked");
        Assert.Equal("0", _player["RATING"]);
    }

    [Fact]
    public async Task A_like_given_in_the_player_reaches_the_phone()
    {
        using var socket = await _host.OpenSocketAsync("/api/ws?client=a");
        await _player.SetAsync("RATING", "5");
        var state = await socket.WaitForJsonAsync(j => j.TryGetProperty("media", out var m) && m.GetProperty("liked").ValueKind == System.Text.Json.JsonValueKind.True);
        Assert.Equal("bridge", state.GetProperty("media").GetProperty("source").GetString());
    }

    [Fact]
    public async Task A_like_the_player_refuses_is_not_shown()
    {
        _player.Stubborn = true;
        await _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.ToggleLike));
        await TestHost.EventuallyAsync(() => _player.Orders.Contains("TOGGLE_THUMBS_UP"), "order received");
        await Task.Delay(200);
        Assert.False(Current.Liked);
    }

    [Fact]
    public async Task Pause_never_starts_a_paused_player()
    {
        await _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Pause));
        await _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Next));
        await TestHost.EventuallyAsync(() => !_player.Orders.IsEmpty, "next");
        Assert.DoesNotContain("TOGGLE_PLAYING", _player.Orders);
    }

    [Fact]
    public async Task Two_orders_to_play_do_not_cancel_each_other()
    {
        await Task.WhenAll(
            _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play)),
            _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play)),
            _host.App.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play)));
        await TestHost.EventuallyAsync(() => Current.State == PlaybackState.Playing, "playing");
        await Task.Delay(200);
        Assert.Single(_player.Orders);
    }

    [Fact]
    public async Task The_last_player_that_started_is_in_charge()
    {
        await using var other = await FakeWnpPlayer.ConnectAsync(_host.App.BridgePort!.Value, "Other player");
        await _player.SetAsync("STATE", "PLAYING");
        await TestHost.EventuallyAsync(() => Current.AppName == "Test player", "first player");
        await Task.Delay(30);
        await other.SetAsync("STATE", "PLAYING");
        await TestHost.EventuallyAsync(() => Current.AppName == "Other player", "second player");
        // Pausing does not change who is in charge.
        await other.SetAsync("STATE", "PAUSED");
        await Task.Delay(200);
        Assert.Equal("Other player", Current.AppName);
    }

    [Fact]
    public async Task When_the_player_leaves_the_fallback_takes_over()
    {
        await _player.DisposeAsync();
        await TestHost.EventuallyAsync(() => Current.Source == "fake", "fallback");
        Assert.False(Current.Can.Like);
    }

    [Fact]
    public async Task Broken_messages_do_not_disconnect_the_player()
    {
        await _player.SendRawAsync("");
        await _player.SendRawAsync("WHATEVER");
        await _player.SendRawAsync("DURATION ::::");
        await _player.SendRawAsync("ERROR something broke");
        await _player.SetAsync("TITLE", "Still here");
        await TestHost.EventuallyAsync(() => Current.Title == "Still here", "title");
    }

    [Fact]
    public async Task A_message_that_is_too_long_closes_only_that_player()
    {
        await _player.SendRawAsync("TITLE " + new string('x', 20_000));
        await TestHost.EventuallyAsync(() => Current.Source == "fake", "disconnected");
        await using var again = await FakeWnpPlayer.ConnectAsync(_host.App.BridgePort!.Value);
        await TestHost.EventuallyAsync(() => Current.Source == "bridge", "connected again");
    }

    [Fact]
    public async Task Something_that_never_identifies_itself_is_not_a_player()
    {
        await _player.DisposeAsync();
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_host.App.BridgePort}/"), CancellationToken.None);
        await Task.Delay(200);
        Assert.Equal("fake", Current.Source);
    }

    [Fact]
    public async Task Origins_can_be_restricted()
    {
        _host.App.Config.Update(c => c.Bridge.AllowedOrigins.Add("https://player.example"));
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", "https://evil.example");
        await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_host.App.BridgePort}/"), CancellationToken.None));
    }

    [Fact]
    public async Task The_host_downloads_the_cover_and_serves_it()
    {
        byte[] image = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/cover.png", () => Results.Bytes(image, "image/png"));
        server.MapGet("/moved", () => Results.Redirect("/cover.png"));
        server.MapGet("/page", () => Results.Content("<html>", "text/html"));
        await server.StartAsync();
        var url = server.Urls.First();

        await _player.SetAsync("COVER", $"{url}/moved");
        await TestHost.EventuallyAsync(() => Current.CoverKey is not null, "cover");
        using var phone = _host.CreatePhone();
        var response = await phone.GetAsync($"/api/cover/{Current.CoverKey}");
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(image, await response.Content.ReadAsByteArrayAsync());

        // A page is not a cover.
        await _player.SetAsync("COVER", $"{url}/page");
        await TestHost.EventuallyAsync(() => Current.CoverKey is null, "no cover");
        await Task.Delay(200);
        Assert.Null(Current.CoverKey);
    }
}

public sealed class PlayerBridgePortTests
{
    [Fact]
    public async Task Works_without_the_bridge_when_the_port_is_taken()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;

        await using var host = await TestHost.StartAsync();
        await using var bridge = new PlayerBridge(port, host.App.Config, host.App.Covers, TimeProvider.System, host.App.Loggers);
        await bridge.StartAsync();

        Assert.Contains(port.ToString(), bridge.Error);
        Assert.False(bridge.IsAvailable);
        Assert.Equal("fake", host.App.Media.Current.Source);
    }

    [Fact]
    public async Task Covers_on_the_local_network_are_refused()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await using var host = await TestHost.StartAsync();
        using var covers = new CoverCache(Microsoft.Extensions.Logging.Abstractions.NullLogger<CoverCache>.Instance);

        Assert.Null(await covers.DownloadAsync($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/a.png"));
        Assert.Null(await covers.DownloadAsync($"http://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/a.png"));
        Assert.False(listener.Pending());
    }
}
