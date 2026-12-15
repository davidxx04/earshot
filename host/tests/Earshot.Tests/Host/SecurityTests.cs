using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Earshot.Host.Web;

namespace Earshot.Tests.Host;

public sealed class PublicPortTests : IAsyncLifetime
{
    private TestHost _host = null!;

    public async Task InitializeAsync() => _host = await TestHost.StartAsync(bridge: true);

    public async Task DisposeAsync() => await _host.DisposeAsync();

    public static TheoryData<string, string> ProtectedEndpoints => new()
    {
        { "GET", "/api/session" },
        { "GET", "/api/state" },
        { "GET", "/api/ws" },
        { "GET", "/api/stream?quality=high" },
        { "GET", "/api/cover/abc" },
        { "POST", "/api/media/next" },
        { "POST", "/api/media/select" },
        { "POST", "/api/players/open" },
        { "POST", "/api/unpair" },
        { "GET", "/api/remote/windows" },
        { "GET", "/api/remote/icon/1" },
        { "GET", "/api/remote/ws" },
        { "GET", "/api/anything-else" },
        { "GET", "/API/STATE" },
        { "GET", "/%61pi/state" },
        { "GET", "/./api/state" },
    };

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public async Task Without_a_token_there_is_no_entry(string method, string path)
    {
        using var stranger = _host.CreateStranger();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(stranger, method, path)).StatusCode);

        using var wrong = _host.CreatePhone("not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(wrong, method, path)).StatusCode);
    }

    [Theory]
    [InlineData("same-origin", HttpStatusCode.OK)]
    [InlineData("same-site", HttpStatusCode.Forbidden)] // another device of the tailnet
    [InlineData("cross-site", HttpStatusCode.Forbidden)]
    [InlineData("none", HttpStatusCode.Forbidden)]
    public async Task Only_the_app_itself_reaches_the_api(string fetchSite, HttpStatusCode expected)
    {
        using var phone = _host.CreatePhone();
        phone.DefaultRequestHeaders.Add("Sec-Fetch-Site", fetchSite);
        Assert.Equal(expected, (await phone.GetAsync("/api/state")).StatusCode);
    }

    [Theory]
    [InlineData("100.64.0.2", HttpStatusCode.OK)]
    [InlineData("203.0.113.9", HttpStatusCode.Forbidden)] // the internet, through Funnel
    public async Task Nothing_from_the_internet_comes_in(string forwardedFor, HttpStatusCode expected)
    {
        using var phone = _host.CreatePhone();
        phone.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor);
        Assert.Equal(expected, (await phone.GetAsync("/api/state")).StatusCode);
        Assert.Equal(expected, (await phone.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Coming_from_localhost_proves_nothing()
    {
        // All these requests come from 127.0.0.1, as the ones that Tailscale forwards.
        using var stranger = _host.CreateStranger();
        stranger.DefaultRequestHeaders.Add("X-Forwarded-For", "127.0.0.1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/state")).StatusCode);
    }

    [Fact]
    public async Task A_double_slash_does_not_skip_the_check()
    {
        using var stranger = _host.CreateStranger();
        var response = await stranger.GetAsync(new Uri($"{_host.PublicUrl}//api/state"));
        Assert.DoesNotContain("media", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task With_a_token_it_works()
    {
        using var phone = _host.CreatePhone();
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/state")).StatusCode);
        Assert.Equal("Test phone", (await phone.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("device").GetString());
    }

    [Fact]
    public async Task The_health_check_is_open_and_says_nothing()
    {
        using var stranger = _host.CreateStranger();
        Assert.Equal("""{"status":"ok"}""", await stranger.GetStringAsync("/health"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://evil.example")]
    [InlineData("null")]
    public async Task Orders_from_other_sites_are_refused(string? origin)
    {
        using var phone = _host.CreatePhone();
        phone.DefaultRequestHeaders.Remove("Origin");
        if (origin is not null)
        {
            phone.DefaultRequestHeaders.Add("Origin", origin);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.PostAsJsonAsync("/api/media/next", new { })).StatusCode);
        Assert.Empty(_host.Media.Commands);
    }

    [Fact]
    public async Task The_phone_opens_only_an_app_that_has_played()
    {
        using var phone = _host.CreatePhone();
        Assert.Equal(HttpStatusCode.NoContent, (await phone.PostAsJsonAsync("/api/players/open", new { id = "fake-player" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.PostAsJsonAsync("/api/players/open", new { id = @"C:\Windows\System32\cmd.exe" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.PostAsJsonAsync("/api/players/open", new { })).StatusCode);
        Assert.Equal(["fake-player", @"C:\Windows\System32\cmd.exe"], _host.Media.Opened);
    }

    [Theory]
    [InlineData("/api/ws")]
    [InlineData("/api/remote/ws")]
    public async Task WebSockets_from_other_sites_are_refused(string path)
    {
        await Assert.ThrowsAsync<WebSocketException>(() => _host.OpenSocketAsync(path, origin: "https://evil.example"));
        await Assert.ThrowsAsync<WebSocketException>(() => _host.OpenSocketAsync(path, token: "not-a-real-token"));
        using var good = await _host.OpenSocketAsync(path);
        Assert.Equal(WebSocketState.Open, good.Socket.State);
    }

    [Fact]
    public async Task Other_host_names_are_refused()
    {
        using var phone = _host.CreatePhone();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/state") { Headers = { Host = "evil.example" } };
        Assert.Equal(HttpStatusCode.MisdirectedRequest, (await phone.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task The_name_of_the_tailnet_is_accepted()
    {
        _host.TailscaleExe = "tailscale.exe";
        _host.Commands.Answer = _ => new(0, """{"BackendState":"Running","Self":{"DNSName":"laptop.tail1234.ts.net."}}""");
        await _host.App.Tailscale.ReadStatusAsync();
        using var phone = _host.CreatePhone();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/state") { Headers = { Host = "laptop.tail1234.ts.net" } };
        phone.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task A_revoked_phone_is_disconnected_at_once()
    {
        var token = _host.PairDevice();
        using var socket = await _host.OpenSocketAsync("/api/ws?client=a", token);
        await socket.ReceiveTextAsync();
        _host.App.Devices.RevokeAll();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            while (await socket.ReceiveTextAsync() is not null)
            {
            }
            throw new WebSocketException("closed");
        });
        using var phone = _host.CreatePhone(token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/state")).StatusCode);
    }

    [Fact]
    public async Task Revoking_works_after_other_connections_of_the_phone_have_ended()
    {
        var token = _host.PairDevice();
        for (var i = 0; i < 3; i++)
        {
            var closed = await _host.OpenSocketAsync("/api/ws?client=old", token);
            await closed.ReceiveTextAsync();
            await closed.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            closed.Dispose();
        }
        using var alive = await _host.OpenSocketAsync("/api/ws?client=new", token);
        await alive.ReceiveTextAsync();
        _host.PairDevice();

        _host.App.Devices.RevokeAll();

        Assert.Empty(_host.App.Devices.List());
        await TestHost.EventuallyAsync(() => _host.App.Listeners.Count == 0, "no listeners");
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            while (await alive.ReceiveTextAsync() is not null)
            {
            }
            throw new WebSocketException("closed");
        });
    }

    [Fact]
    public async Task There_is_no_cors()
    {
        using var phone = _host.CreatePhone();
        var response = await phone.GetAsync("/api/state");
        Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Pages_cannot_be_framed_or_load_from_other_sites()
    {
        using var stranger = _host.CreateStranger();
        var response = await stranger.GetAsync("/");
        var policy = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("script-src 'self'", policy);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Big_bodies_are_refused()
    {
        using var phone = _host.CreatePhone();
        var response = await phone.PostAsync("/api/pair", new StringContent(new string('x', 200_000), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Big_messages_close_the_socket()
    {
        using var socket = await _host.OpenSocketAsync("/api/ws");
        await socket.SendAsync(new string('x', 100_000));
        while (await socket.ReceiveTextAsync() is not null)
        {
        }
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, socket.Socket.CloseStatus);
    }

    [Theory]
    [InlineData("/api/media/explode")]
    [InlineData("/api/media/seek")]
    [InlineData("/api/media/volume")]
    public async Task Wrong_orders_are_refused(string path)
    {
        using var phone = _host.CreatePhone();
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.PostAsJsonAsync(path, new { })).StatusCode);
    }

    [Fact]
    public async Task Every_port_listens_only_on_loopback()
    {
        int[] ports = [_host.App.PublicPort, _host.App.AdminPort, _host.App.BridgePort!.Value];
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => ports.Contains(l.Port)).ToList();
        Assert.Equal(3, listeners.Count);
        Assert.All(listeners, l => Assert.Equal(IPAddress.Loopback, l.Address));

        foreach (var address in LocalAddresses())
        {
            foreach (var port in ports)
            {
                using var client = new TcpClient();
                await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(address, port));
            }
        }
    }

    [Fact]
    public async Task The_settings_panel_is_not_on_the_public_port()
    {
        using var phone = _host.CreatePhone();
        phone.DefaultRequestHeaders.Add("Authorization", $"Bearer {_host.App.AdminToken}");
        foreach (var path in new[] { "/api/status", "/api/config", "/api/devices", "/api/log", "/api/setup" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await phone.PostAsJsonAsync("/api/pairing/link", new { })).StatusCode);
    }

    internal static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
            if (!client.DefaultRequestHeaders.Contains("Origin"))
            {
                request.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            }
        }
        return client.SendAsync(request);
    }

    private static IEnumerable<IPAddress> LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(a => a.Address)
        .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
        .Take(2);
}

public sealed class PairingTests : IAsyncLifetime
{
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private TestHost _host = null!;
    private HttpClient _stranger = null!;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync(_clock);
        _stranger = _host.CreateStranger();
        _stranger.DefaultRequestHeaders.Add("Origin", _host.PublicUrl);
    }

    public async Task DisposeAsync()
    {
        _stranger.Dispose();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task The_link_pairs_once_and_gives_a_safe_cookie()
    {
        var token = _host.App.Pairing.CreateLink().Token;
        var response = await PairAsync(new { token, name = "Pixel" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith($"{PublicServer.DeviceCookie}=", cookie);
        foreach (var flag in new[] { "httponly", "secure", "samesite=strict", "path=/", "max-age=" })
        {
            Assert.Contains(flag, cookie, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);

        var value = cookie.Split(';')[0].Split('=', 2)[1];
        using var phone = _host.CreatePhone(value);
        Assert.Equal("Pixel", (await phone.GetFromJsonAsync<JsonElement>("/api/session")).GetProperty("device").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { token, name = "Again" })).StatusCode);
        Assert.Single(_host.App.Devices.List());
    }

    [Fact]
    public async Task An_expired_link_does_not_pair()
    {
        var token = _host.App.Pairing.CreateLink().Token;
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { token })).StatusCode);
    }

    [Fact]
    public async Task The_code_pairs_once()
    {
        var code = _host.App.Pairing.CreateCode().Code;
        Assert.Equal(HttpStatusCode.OK, (await PairAsync(new { code })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { code })).StatusCode);
    }

    [Fact]
    public async Task An_expired_code_does_not_pair()
    {
        var code = _host.App.Pairing.CreateCode().Code;
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { code })).StatusCode);
    }

    [Fact]
    public async Task Guessing_the_code_kills_it()
    {
        var code = _host.App.Pairing.CreateCode().Code;
        var wrong = code == "111111" ? "222222" : "111111";
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { code = wrong })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { code })).StatusCode);
    }

    [Fact]
    public async Task Too_many_wrong_codes_have_to_wait()
    {
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { code = "000000" })).StatusCode);
        }
        var code = _host.App.Pairing.CreateCode().Code;
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PairAsync(new { code })).StatusCode);
        _clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.OK, (await PairAsync(new { code })).StatusCode);
    }

    [Fact]
    public async Task Wrong_links_do_not_block_pairing()
    {
        // Any page can open /pair with junk, and the app then sends it.
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(new { token = "nope" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await PairAsync(new { token = _host.App.Pairing.CreateLink().Token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PairAsync(new { code = _host.App.Pairing.CreateCode().Code })).StatusCode);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"token":""}""")]
    [InlineData("""{"code":"12345"}""")]
    [InlineData("""{"code":"1234567"}""")]
    [InlineData("""{"token":null,"code":null}""")]
    public async Task Incomplete_requests_do_not_pair(string body)
    {
        _host.App.Pairing.CreateLink();
        _host.App.Pairing.CreateCode();
        var response = await _stranger.PostAsync("/api/pair", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_host.App.Devices.List());
    }

    [Fact]
    public async Task Unpairing_from_the_phone_works()
    {
        var token = _host.PairDevice();
        using var phone = _host.CreatePhone(token);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.PostAsJsonAsync("/api/unpair", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/session")).StatusCode);
    }

    private Task<HttpResponseMessage> PairAsync(object body) => _stranger.PostAsJsonAsync("/api/pair", body);
}
