using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Earshot.Host.Infrastructure;
using Earshot.Host.Setup;

namespace Earshot.Tests.Host;

public sealed class AdminTests : IAsyncLifetime
{
    /// <summary>With a phone. The @ is replaced with the address its traffic comes from, or with nothing if it goes through a relay.</summary>
    private const string SignedIn =
        """
        {"BackendState":"Running","Self":{"DNSName":"laptop.tail1234.ts.net.","UserID":7},"CertDomains":["laptop.tail1234.ts.net"],
         "User":{"7":{"LoginName":"someone@example.com"}},
         "Peer":{"nodekey:a":{"DNSName":"pixel-7.tail1234.ts.net.","OS":"android","Online":true,"Active":true,"CurAddr":"@","Relay":"mad",
                              "TailscaleIPs":["100.64.0.2"]}}}
        """;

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
    [InlineData("GET", "/api/pairing/tailscale")]
    [InlineData("GET", "/api/windows")]
    [InlineData("GET", "/api/log")]
    [InlineData("POST", "/api/setup/run")]
    [InlineData("POST", "/api/setup/undo")]
    [InlineData("POST", "/api/streaming/pause")]
    [InlineData("POST", "/api/media/next")]
    [InlineData("POST", "/api/launch/new")]
    [InlineData("POST", "/api/extension/install")]
    public async Task Without_the_token_there_is_no_entry(string method, string path)
    {
        using var stranger = new HttpClient { BaseAddress = new Uri(_host.AdminUrl) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await PublicPortTests.SendAsync(stranger, method, path)).StatusCode);
        stranger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await PublicPortTests.SendAsync(stranger, method, path)).StatusCode);
    }

    [Fact]
    public async Task Without_spicetify_the_extension_is_not_offered_and_never_installed()
    {
        var status = await (await _admin.GetAsync("/api/status")).Content.ReadFromJsonAsync<JsonElement>();
        var extension = status.GetProperty("extension");
        Assert.False(extension.GetProperty("available").GetBoolean());
        Assert.False(extension.GetProperty("installed").GetBoolean());
        Assert.Equal("idle", extension.GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsync("/api/extension/install", null)).StatusCode);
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

    [Theory]
    [InlineData(@"\\server\share\ffmpeg.exe")]
    [InlineData("//server/share/ffmpeg.exe")]
    [InlineData("ffmpeg.exe")]
    [InlineData(@"C:\Tools\ffmpeg.bat")]
    public async Task FFmpeg_is_a_program_on_this_PC(string path)
    {
        var changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(await GetAsync("/api/config"))!;
        changed["ffmpegPath"] = path;
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync("/api/config", changed)).StatusCode);
        changed["ffmpegPath"] = @"C:\Tools\ffmpeg.exe";
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutAsJsonAsync("/api/config", changed)).StatusCode);
    }

    [Fact]
    public async Task The_address_of_the_panel_opens_it_once()
    {
        var code = new Uri(_host.App.NewPanelUrl()).Fragment[1..];
        Assert.DoesNotContain(_host.App.AdminToken, _host.App.NewPanelUrl());
        using var browser = new HttpClient { BaseAddress = new Uri(_host.AdminUrl) };
        var first = await browser.PostAsJsonAsync("/api/launch", new { code });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(_host.App.AdminToken, (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/launch", new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/launch", new { code = "made-up" })).StatusCode);

        // A second Earshot.exe asks the running one for a code.
        var answer = await (await _admin.PostAsync("/api/launch/new", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/launch", new { code = answer.GetProperty("code").GetString() })).StatusCode);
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

    [Fact]
    public async Task The_panel_knows_the_account_and_the_phones_of_the_tailnet()
    {
        UseTailscale(route: 443);
        var status = await GetAsync("/api/status");
        Assert.Equal(0, status.GetProperty("devices").GetInt32());
        var tailscale = status.GetProperty("tailscale");
        Assert.Equal("someone@example.com", tailscale.GetProperty("account").GetString());
        var phone = Assert.Single(tailscale.GetProperty("phones").EnumerateArray());
        Assert.Equal("pixel-7", phone.GetProperty("name").GetString());
        Assert.True(phone.GetProperty("online").GetBoolean());

        _host.PairDevice();
        Assert.Equal(1, (await GetAsync("/api/status")).GetProperty("devices").GetInt32());
    }

    [Fact]
    public async Task There_is_a_code_to_get_tailscale_on_the_phone()
    {
        var qr = await GetAsync("/api/pairing/tailscale");
        Assert.Equal("https://play.google.com/store/apps/details?id=com.tailscale.ipn", qr.GetProperty("url").GetString());
        Assert.StartsWith("<svg", qr.GetProperty("svg").GetString());
    }

    [Fact]
    public async Task Each_phone_knows_how_it_is_connected()
    {
        UseTailscale(route: 443);
        using var phone = await _host.OpenSocketAsync("/api/ws?client=phone", address: "100.64.0.2");
        using var local = await _host.OpenSocketAsync("/api/ws?client=local");
        await TestHost.EventuallyAsync(() => _host.App.State.HasClients, "the phone is connected");

        await _host.App.RefreshAsync();
        await phone.WaitForJsonAsync(m => IsState(m) && Connection(m) == "direct");
        Assert.Equal("unknown", Connection(await local.WaitForJsonAsync(IsState)));

        UseTailscale(route: 443, phoneAddress: "");
        await _host.App.RefreshAsync();
        await _host.App.RefreshAsync();
        await phone.WaitForJsonAsync(m => IsState(m) && Connection(m) == "relayed");

        static bool IsState(JsonElement message) => message.GetProperty("type").GetString() == "state";
        static string? Connection(JsonElement message) => message.GetProperty("connection").GetString();
    }

    [Fact]
    public async Task A_pending_restart_is_seen_by_everybody()
    {
        using var phone = await _host.OpenSocketAsync("/api/ws?client=phone");
        await TestHost.EventuallyAsync(() => _host.App.State.HasClients, "the phone is connected");
        Assert.False((await GetAsync("/api/status")).GetProperty("restartPending").GetBoolean());
        _host.RestartPending = true;
        await _host.App.RefreshAsync();
        await phone.WaitForJsonAsync(m => m.GetProperty("type").GetString() == "state" && m.GetProperty("restartPending").GetBoolean());
        Assert.True((await GetAsync("/api/status")).GetProperty("restartPending").GetBoolean());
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
        Assert.Equal(8, lines.Length);
        Assert.Contains(lines, l => l.Contains("Copy this program to"));
        Assert.Contains(lines, l => l.Contains("Tailscale.Tailscale"));
        Assert.Contains(lines, l => l.Contains("Only one cable"));
        Assert.Contains(lines, l => l.Contains("tailscale serve --bg"));
        Assert.Empty(_host.Commands.Commands);
        Assert.False(_host.Startup.IsEnabled);
    }

    [Fact]
    public async Task The_route_is_created_with_serve_and_never_with_the_public_variant()
    {
        UseTailscale(route: null);
        var outcome = await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort, TimeSpan.Zero);
        Assert.Equal(Earshot.Core.Setup.SetupState.Done, outcome.State);
        Assert.Contains($"tailscale serve --bg --https=443 http://127.0.0.1:{_host.App.PublicPort}", _host.Commands.Commands);
        Assert.True(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
        Assert.DoesNotContain(_host.Commands.Commands, c => c.Contains("funnel") || c.Contains("reset"));
    }

    [Fact]
    public async Task A_route_of_another_program_is_not_replaced()
    {
        UseTailscale(route: 443, target: 3000);
        await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort, TimeSpan.Zero);
        Assert.Contains($"tailscale serve --bg --https=8443 http://127.0.0.1:{_host.App.PublicPort}", _host.Commands.Commands);
    }

    [Fact]
    public async Task If_tailscale_asks_for_something_the_link_is_shown()
    {
        _host.TailscaleExe = "tailscale.exe";
        _host.Commands.Answer = command => command.Contains("--bg")
            ? new CommandResult(-1, "Serve is not enabled on your tailnet.\nTo enable, visit:\n https://login.tailscale.com/f/serve?node=abc")
            : new CommandResult(0, "{}");
        var outcome = await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort, TimeSpan.Zero);
        Assert.Equal(Earshot.Core.Setup.SetupState.NeedsUser, outcome.State);
        Assert.Equal("https://login.tailscale.com/f/serve?node=abc", outcome.Link);
        Assert.Contains("open https://login.tailscale.com/f/serve?node=abc", _host.Commands.Commands);
        Assert.False(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
    }

    [Fact]
    public async Task Once_serve_is_enabled_in_its_page_the_route_is_created_without_pressing_anything()
    {
        UseTailscale(route: null);
        var answer = _host.Commands.Answer;
        _host.Commands.Answer = command => command.Contains("--bg")
            ? new CommandResult(-1, "Serve is not enabled on your tailnet.\nTo enable, visit:\n https://login.tailscale.com/f/serve?node=abc")
            : answer(command);
        _host.App.Tailscale.ConsentPoll = TimeSpan.FromMilliseconds(10);
        var reports = new List<(string Message, string? Link)>();

        var creating = _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort, TimeSpan.FromSeconds(30), (message, link) => reports.Add((message, link)));
        await Task.Delay(100);
        Assert.False(creating.IsCompleted);
        UseTailscale(route: 443); // accepted: now the command works

        Assert.Equal(Earshot.Core.Setup.SetupState.Done, (await creating).State);
        Assert.Single(_host.Commands.Commands, c => c.StartsWith("open "));
        Assert.Equal("https://login.tailscale.com/f/serve?node=abc", Assert.Single(reports).Link);
        Assert.True(_host.App.Config.Read(c => c.Setup.ServeRouteCreated));
    }

    [Fact]
    public async Task Windows_is_never_restarted_in_safe_mode()
    {
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync("/api/system/restart", new { })).StatusCode);
        Assert.DoesNotContain(_host.Commands.Commands, c => c.Contains("shutdown"));
    }

    [Fact]
    public async Task Undo_puts_everything_back()
    {
        UseTailscale(route: null);
        await _host.App.Tailscale.CreateRouteAsync(_host.App.PublicPort, TimeSpan.Zero);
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
        var author = new Authenticode.Signer("423 734 177", "FR");
        var signed = Path.Combine(Environment.SystemDirectory, "taskmgr.exe");
        Assert.False(Authenticode.IsSignedBy(signed, author));
        // Our own test assembly is not signed at all.
        Assert.False(Authenticode.IsSignedBy(typeof(AdminTests).Assembly.Location, author));
        Assert.False(Authenticode.IsSignedBy("does-not-exist.exe", author));
    }

    [Fact]
    public void The_signer_is_known_by_its_registration_number_and_not_by_its_name()
    {
        var author = new Authenticode.Signer("423 734 177", "FR");
        Assert.True(Authenticode.Names(new X500DistinguishedName("CN=Some Name, SERIALNUMBER=423 734 177, C=FR"), author));
        Assert.False(Authenticode.Names(new X500DistinguishedName("CN=Some Name, SERIALNUMBER=423 734 178, C=FR"), author));
        Assert.False(Authenticode.Names(new X500DistinguishedName("CN=Some Name, SERIALNUMBER=423 734 177, C=US"), author));
        // The number inside another field is only text.
        Assert.False(Authenticode.Names(new X500DistinguishedName("CN=\"SERIALNUMBER=423 734 177\", O=VB-AUDIO, C=FR"), author));
    }

    /// <summary>A signed-in Tailscale, with a route or without.</summary>
    private void UseTailscale(int? route, int? target = null, string phoneAddress = "203.0.113.5:41641")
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
            "tailscale status --json" => new CommandResult(0, SignedIn.Replace("@\"", phoneAddress + "\"")),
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
