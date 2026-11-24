using System.Net.Sockets;
using System.Text;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Host.Web;
using Microsoft.Extensions.Time.Testing;

namespace Earshot.Tests.Host;

/// <summary>Automatic pause and output switching through the real host, with a fake clock.</summary>
public sealed class PlaybackTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private TestHost _host = null!;

    public async Task InitializeAsync() => _host = await TestHost.StartAsync(_clock);

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Listening_switches_the_output_and_losing_the_connection_pauses_and_restores()
    {
        await _host.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play));
        var socket = await ListenAsync();
        Assert.Equal(["switch"], _host.Output.Log);

        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.Output.Log.Count == 2, "output restored");
        Assert.Equal(["switch", "restore"], _host.Output.Log);
        Assert.Equal(PlaybackState.Paused, _host.Media.Current.State);
        Assert.True((await _host.ReadStateAsync()).GetProperty("pausedByEarshot").GetBoolean());

        // Coming back: first the output, then the music.
        using var again = await ListenAsync();
        await TestHost.EventuallyAsync(() => _host.Media.Current.State == PlaybackState.Playing, "resumed");
        Assert.Equal(["switch", "restore", "switch"], _host.Output.Log);
        Assert.False((await _host.ReadStateAsync()).GetProperty("pausedByEarshot").GetBoolean());
    }

    [Fact]
    public async Task What_the_user_paused_stays_paused()
    {
        await _host.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play));
        var socket = await ListenAsync();
        await _host.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Pause));
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.Output.Log.Count == 2, "output restored");

        using var again = await ListenAsync();
        await Task.Delay(200);
        Assert.Equal(PlaybackState.Paused, _host.Media.Current.State);
    }

    [Fact]
    public async Task A_short_loss_is_not_noticed()
    {
        await _host.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play));
        await LoseAsync(await ListenAsync());
        await AdvanceAsync(10);
        using var again = await ListenAsync();
        await AdvanceAsync(30);
        Assert.Equal(PlaybackState.Playing, _host.Media.Current.State);
        Assert.Equal(["switch"], _host.Output.Log);
    }

    [Fact]
    public async Task The_previous_output_survives_a_crash()
    {
        using var socket = await ListenAsync();
        // This is what makes it possible: it is in the config before the switch.
        Assert.Equal("speakers", _host.App.Config.Read(c => c.Audio.PreviousOutput)!.Multimedia);
        _host.App.Output.Restore();
        Assert.Equal("speakers", _host.Output.GetDefaults()!.Multimedia);
        Assert.Null(_host.App.Config.Read(c => c.Audio.PreviousOutput));
    }

    [Fact]
    public async Task An_output_chosen_by_the_user_meanwhile_is_respected()
    {
        var socket = await ListenAsync();
        _host.Output.Output = new SavedOutput("tv", "tv", "tv"); // as if done from Windows
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.App.Config.Read(c => c.Audio.PreviousOutput) is null, "released");
        Assert.Equal("tv", _host.Output.GetDefaults()!.Multimedia);
    }

    [Fact]
    public async Task If_the_previous_output_was_unplugged_another_one_is_used()
    {
        var socket = await ListenAsync();
        _host.Output.Missing.Add("speakers");
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.App.Config.Read(c => c.Audio.PreviousOutput) is null, "released");
        Assert.Equal(new SavedOutput("other", "other", "headset"), _host.Output.Output);
    }

    [Fact]
    public async Task Only_the_roles_that_are_still_on_the_cable_go_back()
    {
        var socket = await ListenAsync();
        _host.Output.Output = _host.Output.Output with { Console = "tv", Multimedia = "tv" };
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.App.Config.Read(c => c.Audio.PreviousOutput) is null, "released");
        Assert.Equal(new SavedOutput("tv", "tv", "headset"), _host.Output.Output);
    }

    [Fact]
    public async Task A_failure_of_windows_does_not_stop_the_rest()
    {
        await _host.Media.ExecuteAsync(new MediaCommand(MediaCommandType.Play));
        _host.Output.Failure = new InvalidOperationException("The driver is not in the mood");
        var socket = await ListenAsync(expectSwitch: false);
        await TestHost.EventuallyAsync(() => _host.Output.Failure is null, "failed");
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await TestHost.EventuallyAsync(() => _host.Media.Current.State == PlaybackState.Paused, "paused");
        using var again = await ListenAsync(expectSwitch: false);
        await TestHost.EventuallyAsync(() => _host.Media.Current.State == PlaybackState.Playing, "resumed");
        Assert.Equal(["switch"], _host.Output.Log);
        await _host.App.DisposeAsync();
        Assert.Equal(["switch", "restore"], _host.Output.Log);
    }

    [Fact]
    public async Task Without_the_cable_the_output_is_not_touched()
    {
        _host.Output.HasCable = false;
        var socket = await ListenAsync(expectSwitch: false);
        await LoseAsync(socket);
        await AdvanceAsync(21);
        await Task.Delay(100);
        Assert.Empty(_host.Output.Log);
    }

    [Fact]
    public async Task Disabling_the_option_while_listening_restores_the_output()
    {
        using var socket = await ListenAsync();
        _host.App.Config.Update(c => c.Audio.SwitchOutput = false);
        await TestHost.EventuallyAsync(() => _host.Output.Log.Count == 2, "restored");
    }

    [Fact]
    public async Task Closing_the_program_restores_the_output()
    {
        using var socket = await ListenAsync();
        await _host.App.DisposeAsync();
        Assert.Equal(["switch", "restore"], _host.Output.Log);
    }

    private async Task<TestSocket> ListenAsync(bool expectSwitch = true)
    {
        var switches = _host.Output.Log.Count(l => l == "switch");
        var isOnCable = _host.Output.IsCableDefault;
        var socket = await _host.OpenSocketAsync("/api/ws?client=phone");
        await socket.SendAsync("""{"type":"listening","value":true}""");
        await TestHost.EventuallyAsync(() => _host.App.Listeners.Count == 1, "listening");
        if (expectSwitch && !isOnCable)
        {
            await TestHost.EventuallyAsync(() => _host.Output.Log.Count(l => l == "switch") == switches + 1, "output switched");
        }
        return socket;
    }

    private async Task LoseAsync(TestSocket socket)
    {
        socket.Dispose();
        await TestHost.EventuallyAsync(() => _host.App.Listeners.Count == 0, "lost");
    }

    private async Task AdvanceAsync(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }
    }
}

public sealed class KeepAliveTests
{
    /// <summary>
    /// A phone that loses its signal does not close anything. This one opens the WebSocket by hand and then never answers the
    /// pings, which is what that looks like from the PC.
    /// </summary>
    [Fact]
    public async Task A_phone_that_stops_answering_is_not_a_listener()
    {
        await using var host = await TestHost.StartAsync();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", host.App.PublicPort);
        var stream = tcp.GetStream();
        var request =
            $"GET /api/ws?client=dead HTTP/1.1\r\nHost: 127.0.0.1:{host.App.PublicPort}\r\nOrigin: {host.PublicUrl}\r\n" +
            $"Cookie: {PublicServer.DeviceCookie}={host.PairDevice()}\r\nConnection: Upgrade\r\nUpgrade: websocket\r\n" +
            "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: MDEyMzQ1Njc4OTAxMjM0NQ==\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        // {"type":"listening","value":true} in one masked frame (mask of zeros).
        var payload = Encoding.UTF8.GetBytes("""{"type":"listening","value":true}""");
        await stream.WriteAsync((byte[])[0x81, (byte)(0x80 | payload.Length), 0, 0, 0, 0, .. payload]);
        await TestHost.EventuallyAsync(() => host.App.Listeners.Count == 1, "listening");

        var start = DateTime.UtcNow;
        await TestHost.EventuallyAsync(() => host.App.Listeners.Count == 0, "noticed", TimeSpan.FromSeconds(25));
        Assert.InRange((DateTime.UtcNow - start).TotalSeconds, 5, 20);
    }
}
