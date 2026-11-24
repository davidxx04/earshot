using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Earshot.Host.Infrastructure;
using Earshot.Host.Setup;

namespace Earshot.Tests.Host;

public sealed class AdminTests : IAsyncLifetime
{
    private const string SignedIn = """{"BackendState":"Running","Self":{"DNSName":"laptop.tail1234.ts.net."},"CertDomains":["laptop.tail1234.ts.net"]}""";

    private TestHost _host = null!;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync();
        _admin = _host.CreateAdmin();
    }

    public async Task DisposeAsync()
    {
        _admin.Dispose();
        await _host.DisposeAsync();
    }

    [Theory]
    [InlineData("GET", "/api/status")]
    [InlineData("GET", "/api/config")]
    [InlineData("PUT", "/api/config")]
    [InlineData("GET", "/api/devices")]
    [InlineData("DELETE", "/api/devices/x")]
    [InlineData("POST", "/api/pairing/link")]
    [InlineData("POST", "/api/pairing/code")]
    [InlineData("GET", "/api/windows")]
    [InlineData("GET", "/api/log")]
    [InlineData("POST", "/api/setup/run")]
    [InlineData("POST", "/api/setup/undo")]
    [InlineData("POST", "/api/streaming/pause")]
    [InlineData("POST", "/api/media/next")]
    public async Task Without_the_token_there_is_no_entry(string method, string path)
    {
        using var stranger = new HttpClient { BaseAddress = new Uri(_host.AdminUrl) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await PublicPortTests.SendAsync(stranger, method, path)).StatusCode);
        stranger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await PublicPortTests.SendAsync(stranger, method, path)).StatusCode);
    }

    [Fact]
    public async Task A_paired_phone_is_not_an_administrator()
    {
        using var phone = new HttpClient { BaseAddress = new Uri(_host.AdminUrl) };
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _host.PairDevice());
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/status")).StatusCode);
    }

    [Theory]
    [InlineData("evil.example", null)]
    [InlineData("laptop.tail1234.ts.net", null)]
    [InlineData(null, "https://evil.example")]
    public async Task Other_hosts_and_origins_are_refused_even_with_the_token(string? host, string? origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        request.Headers.Host = host ?? request.Headers.Host;
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await _admin.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Shows_the_status()
    {
        var status = await GetAsync("/api/status");
        Assert.True(status.GetProperty("safe").GetBoolean());
        Assert.Equal("Night Train Home", status.GetProperty("media").GetProperty("title").GetString());
        Assert.False(status.GetProperty("tailscale").GetProperty("installed").GetBoolean());
    }

    [Fact]
    public async Task Saves_the_settings()
    {
        var config = await GetAsync("/api/config");
        var changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(config)!;
        changed["graceSeconds"] = 45;
        changed["keepDisplayOn"] = true;
        changed["startWithWindows"] = true;
        changed["targetProcess"] = "player";
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutAsJsonAsync("/api/config", changed)).StatusCode);

        Assert.Equal(45, _host.App.Config.Read(c => c.Playback.GraceSeconds));
        Assert.Equal("player", _host.App.Config.Read(c => c.Remote.TargetProcess));
        Assert.True(_host.Power.KeepDisplayOn);
        Assert.True(_host.Startup.IsEnabled);

        changed["graceSeconds"] = 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/config", changed)).StatusCode);
    }

    [Fact]
    public async Task Lists_and_revokes_phones()
    {
        var (device, token) = _host.App.Devices.Add("Pixel");
        var listed = (await GetAsync("/api/devices"))[0];
        Assert.Equal("Pixel", listed.GetProperty("name").GetString());
        Assert.False(listed.TryGetProperty("tokenHash", out _));
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/devices/{device.Id}")).StatusCode);
        Assert.Null(_host.App.Devices.Validate(token));
    }

    [Fact]
    public async Task Without_remote_access_the_link_is_local()
    {
        var link = await PostAsync("/api/pairing/link");
        Assert.StartsWith($"http://localhost:{_host.App.PublicPort}/pair#", link.GetProperty("url").GetString());
        Assert.False(link.GetProperty("remote").GetBoolean());
        Assert.StartsWith("<svg", link.GetProperty("svg").GetString());
    }

    [Theory]
    [InlineData(443, "https://laptop.tail1234.ts.net/pair#")]
    [InlineData(8443, "https://laptop.tail1234.ts.net:8443/pair#")]
    public async Task With_remote_access_the_link_goes_through_the_tailnet(int port, string expected)
    {
        UseTailscale(route: port);
        var link = await PostAsync("/api/pairing/link");
        Assert.StartsWith(expected, link.GetProperty("url").GetString());
        Assert.True(link.GetProperty("remote").GetBoolean());
    }

    [Fact]
    public async Task Pausing_the_stream_is_seen_by_the_phones()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PostAsJsonAsync("/api/streaming/pause", new { })).StatusCode);
        Assert.True((await _host.ReadStateAsync()).GetProperty("audio").GetProperty("streamingPaused").GetBoolean());
        await _admin.PostAsJsonAsync("/api/streaming/resume", new { });
        Assert.False((await _host.ReadStateAsync()).GetProperty("audio").GetProperty("streamingPaused").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/api/streaming/explode", new { })).StatusCode);
    }

    [Fact]
    public async Task The_dry_run_changes_nothing()
    {
        var response = await _admin.PostAsJsonAsync("/api/setup/dry-run", new { });
        var lines = (await response.Content.ReadFromJsonAsync<string[]>())!;
        Assert.Equal(6, lines.Length);
        Assert.Contains(lines, l => l.Contains("Tailscale.Tailscale"));
        Assert.Contains(lines, l => l.Contains("tailscale serve --bg"));
        Assert.Empty(_host.Commands.Commands);
        Assert.False(_host.Startup.IsEnabled);
    }

    [Fact]
    public async Task The_route_is_created_with_serve_and_never_with_the_public_variant()
    {
        UseTailscale(route: null);
        var outcome = await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort);
        Assert.Equal(Earshot.Core.Setup.SetupState.Done, outcome.State);
        Assert.Contains($"tailscale serve --bg --https=443 http://127.0.0.1:{_host.App.PublicPort}", _host.Commands.Commands);
        Assert.True(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
        Assert.DoesNotContain(_host.Commands.Commands, c => c.Contains("funnel") || c.Contains("reset"));
    }

    [Fact]
    public async Task A_route_of_another_program_is_not_replaced()
    {
        UseTailscale(route: 443, target: 3000);
        await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort);
        Assert.Contains($"tailscale serve --bg --https=8443 http://127.0.0.1:{_host.App.PublicPort}", _host.Commands.Commands);
    }

    [Fact]
    public async Task If_tailscale_asks_for_something_the_link_is_shown()
    {
        _host.TailscaleExe = "tailscale.exe";
        _host.Commands.Answer = command => command.Contains("--bg")
            ? new CommandResult(-1, "Serve is not enabled on your tailnet.\nTo enable, visit:\n https://login.tailscale.com/f/serve?node=abc")
            : new CommandResult(0, "{}");
        var outcome = await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort);
        Assert.Equal(Earshot.Core.Setup.SetupState.NeedsUser, outcome.State);
        Assert.Equal("https://login.tailscale.com/f/serve?node=abc", outcome.Link);
        Assert.False(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
    }

    [Fact]
    public async Task Undo_puts_everything_back()
    {
        UseTailscale(route: null);
        await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort);
        UseTailscale(route: 443);
        _host.Startup.Set(true);
        var token = _host.PairDevice();
        _host.App.Output.Switch();
        _host.Commands.Commands.Clear();

        await PostAsync("/api/setup/undo");

        Assert.False(_host.Startup.IsEnabled);
        Assert.Equal(["tailscale serve --https=443 off"], _host.Commands.Commands.Where(c => !c.Contains("status")));
        Assert.Null(_host.App.Devices.Validate(token));
        Assert.Equal("speakers", _host.Output.GetDefaults()!.Multimedia);
        Assert.False(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
    }

    [Fact]
    public async Task Undo_does_not_touch_a_route_that_now_leads_somewhere_else()
    {
        UseTailscale(route: 443, target: 3000);
        _host.App.Config.Update(c => c.Setup.ServeRouteCreated = true);
        Assert.True((await PostAsync("/api/setup/undo")).GetProperty("routeRemoved").GetBoolean());
        Assert.DoesNotContain(_host.Commands.Commands, c => c.Contains("off"));
    }

    [Fact]
    public async Task Undo_says_when_the_route_could_not_be_removed()
    {
        _host.App.Config.Update(c => c.Setup.ServeRouteCreated = true); // and Tailscale is not there
        Assert.False((await PostAsync("/api/setup/undo")).GetProperty("routeRemoved").GetBoolean());
        Assert.True(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
    }

    [Fact]
    public async Task The_name_of_the_pc_is_remembered_while_tailscale_does_not_answer()
    {
        UseTailscale(route: 443);
        await _host.App.Tailscale.ReadStatusAsync();
        _host.Commands.Answer = _ => new CommandResult(-1, "failed to connect to local tailscaled");
        await _host.App.Tailscale.ReadStatusAsync();
        Assert.Equal("laptop.tail1234.ts.net", _host.App.Tailscale.DnsName);
        Assert.False(_host.App.Tailscale.LastStatus.SignedIn);
    }

    [Fact]
    public async Task Undo_does_not_touch_a_route_that_earshot_did_not_create()
    {
        UseTailscale(route: 443);
        await PostAsync("/api/setup/undo");
        Assert.DoesNotContain(_host.Commands.Commands, c => c.Contains("off"));
    }

    [Fact]
    public void Finds_the_newest_audio_cable()
    {
        const string html = """
            <a href="https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack43.zip">
            <a href="https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip">
            <a href="https://evil.example/Download_CABLE/VBCABLE_Driver_Pack99.zip">
            """;
        Assert.Equal("https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip", AudioCableStep.NewestPack(html));
        Assert.Null(AudioCableStep.NewestPack("<html>"));
    }

    [Fact]
    public void Checks_signatures_before_running_anything()
    {
        // Signed by Microsoft, and not by who we ask for.
        var signed = Path.Combine(Environment.SystemDirectory, "taskmgr.exe");
        Assert.False(Authenticode.IsSignedBy(signed, "BUREL VINCENT"));
        // Our own test assembly is not signed at all.
        Assert.False(Authenticode.IsSignedBy(typeof(AdminTests).Assembly.Location, "Earshot"));
        Assert.False(Authenticode.IsSignedBy("does-not-exist.exe", "Earshot"));
    }

    /// <summary>A signed-in Tailscale, with a route or without.</summary>
    private void UseTailscale(int? route, int? target = null)
    {
        _host.TailscaleExe = "tailscale.exe";
        var routes = route is null
            ? "{}"
            : JsonSerializer.Serialize(new
            {
                Web = new Dictionary<string, object>
                {
                    [$"laptop.tail1234.ts.net:{route}"] = new
                    {
                        Handlers = new Dictionary<string, object> { ["/"] = new { Proxy = $"http://127.0.0.1:{target ?? _host.App.PublicPort}" } },
                    },
                },
            });
        _host.Commands.Answer = command => command switch
        {
            "tailscale status --json" => new CommandResult(0, SignedIn),
            "tailscale serve status --json" => new CommandResult(0, routes),
            _ => new CommandResult(0, ""),
        };
    }

    private async Task<JsonElement> GetAsync(string path) => await _admin.GetFromJsonAsync<JsonElement>(path);

    private async Task<JsonElement> PostAsync(string path)
    {
        var response = await _admin.PostAsJsonAsync(path, new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}

public class HostOptionsTests
{
    [Fact]
    public void Safe_mode_never_uses_the_real_player_nor_the_real_bridge_port()
    {
        var options = HostOptions.Parse(["--safe"]);
        Assert.True(options.FakeMedia);
        Assert.Equal(0, options.BridgePort);
        Assert.Equal(9123, HostOptions.Parse(["--safe", "--bridge-port", "9123"]).BridgePort);
    }

    [Theory]
    [InlineData("--nope")]
    [InlineData("--public-port")]
    [InlineData("--public-port", "x")]
    [InlineData("--public-port", "70000")]
    public void Rejects_wrong_options(params string[] args) => Assert.Throws<ArgumentException>(() => HostOptions.Parse(args));

    [Fact]
    public void Reads_the_commands()
    {
        Assert.Equal("run", HostOptions.Parse([]).Command);
        Assert.Equal("mcp", HostOptions.Parse(["mcp"]).Command);
        Assert.True(HostOptions.Parse(["setup", "--dry-run"]).DryRun);
    }
}
