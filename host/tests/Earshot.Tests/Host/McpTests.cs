using System.Diagnostics;
using System.Text.Json;
using Earshot.Core.Media;

namespace Earshot.Tests.Host;

/// <summary>JSON-RPC against the real "Earshot.exe mcp", which talks to a host with the fake player.</summary>
public sealed class McpTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private Process _process = null!;
    private int _nextId;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync();
        _process = Start(_host.App.Paths.Data, _host.App.AdminPort);
    }

    public async Task DisposeAsync()
    {
        _process.StandardInput.Close();
        if (!_process.WaitForExit(5000))
        {
            _process.Kill();
            Assert.Fail("The MCP server did not end when its input was closed");
        }
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task Initialize_list_and_call()
    {
        await InitializeSessionAsync();

        var tools = (await RequestAsync("tools/list", new { })).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order();
        Assert.Equal(
            ["get_status", "list_media_sessions", "next_track", "pause", "play", "previous_track", "select_media_session", "toggle_play_pause"],
            tools);

        var status = JsonDocument.Parse(await CallAsync("get_status")).RootElement;
        Assert.Equal("Night Train Home", status.GetProperty("title").GetString());
        Assert.Equal("paused", status.GetProperty("state").GetString());
        Assert.Equal(0, status.GetProperty("listeners").GetInt32());
    }

    [Fact]
    public async Task Every_order_reaches_the_player()
    {
        await InitializeSessionAsync();
        foreach (var tool in new[] { "play", "pause", "toggle_play_pause", "next_track", "previous_track" })
        {
            await CallAsync(tool);
        }
        Assert.Equal(
            [MediaCommandType.Play, MediaCommandType.Pause, MediaCommandType.TogglePlayPause, MediaCommandType.Next, MediaCommandType.Previous],
            _host.Media.Commands.Select(c => c.Type));
    }

    [Fact]
    public async Task Lists_and_selects_sessions()
    {
        await InitializeSessionAsync();
        Assert.Contains("fake-browser", await CallAsync("list_media_sessions"));
        await CallAsync("select_media_session", new { id = "fake-browser" });
        Assert.True(_host.Media.Sessions.Single(s => s.Id == "fake-browser").Selected);
        await CallAsync("select_media_session");
        Assert.DoesNotContain(_host.Media.Sessions, s => s.Selected);
    }

    [Fact]
    public async Task Says_that_the_host_is_not_running()
    {
        await InitializeSessionAsync();
        await _host.App.DisposeAsync();
        var result = await RequestAsync("tools/call", new { name = "play", arguments = new { } });
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("not running", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    private static Process Start(string data, int adminPort) => Process.Start(new ProcessStartInfo(
        Path.Combine(AppContext.BaseDirectory, "Earshot.exe"), ["mcp", "--data-dir", data, "--admin-port", adminPort.ToString()])
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
    })!;

    private async Task InitializeSessionAsync()
    {
        var result = await RequestAsync("initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "test", version = "1" },
        });
        Assert.Equal("earshot", result.GetProperty("serverInfo").GetProperty("name").GetString());
        await SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });
    }

    private async Task<string> CallAsync(string tool, object? arguments = null)
    {
        var result = await RequestAsync("tools/call", new { name = tool, arguments = arguments ?? new { } });
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.False(result.TryGetProperty("isError", out var error) && error.GetBoolean(), text);
        return text;
    }

    private async Task<JsonElement> RequestAsync(string method, object parameters)
    {
        var id = ++_nextId;
        await SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters });
        using var timeout = new CancellationTokenSource(TestHost.Patience);
        while (true)
        {
            var line = await _process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new InvalidOperationException("The MCP server ended");
            // Everything on the standard output has to be JSON-RPC, or the client would break.
            var message = JsonDocument.Parse(line).RootElement;
            if (message.TryGetProperty("id", out var answered) && answered.GetInt32() == id)
            {
                return message.GetProperty("result").Clone();
            }
        }
    }

    private async Task SendAsync(object message)
    {
        await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
        await _process.StandardInput.FlushAsync();
    }
}
