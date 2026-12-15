using Earshot.Core.Setup;

namespace Earshot.Tests.Core;

public class TailscaleParserTests
{
    [Fact]
    public void Reads_the_status()
    {
        var status = TailscaleParser.ParseStatus(
            """{"BackendState":"Running","Self":{"DNSName":"laptop.tail1234.ts.net."},"CertDomains":["laptop.tail1234.ts.net"]}""");
        Assert.Equal((true, true, "laptop.tail1234.ts.net", true), (status.Installed, status.SignedIn, status.DnsName, status.HttpsEnabled));
        Assert.Null(status.Account);
        Assert.Empty(status.Peers);
    }

    [Fact]
    public void Reads_the_account_and_the_other_devices()
    {
        var status = TailscaleParser.ParseStatus(
            """
            {"BackendState":"Running",
             "Self":{"DNSName":"laptop.tail1234.ts.net.","UserID":12345678901},
             "User":{"12345678901":{"ID":12345678901,"LoginName":"someone@example.com"}},
             "Peer":{
               "nodekey:a":{"HostName":"localhost","DNSName":"pixel-7.tail1234.ts.net.","OS":"android","Online":true,"Active":true,
                            "CurAddr":"","Relay":"mad","TailscaleIPs":["100.64.0.2","fd7a::2"]},
               "nodekey:b":{"HostName":"desktop","OS":"windows","Online":false,"CurAddr":"192.168.1.5:41641","TailscaleIPs":null}}}
            """);
        Assert.Equal("someone@example.com", status.Account);
        var phone = status.Peers[0];
        Assert.Equal(("pixel-7", true, true, true, false), (phone.Name, phone.IsPhone, phone.Online, phone.Active, phone.Direct));
        Assert.Equal(["100.64.0.2", "fd7a::2"], phone.Addresses);
        var other = status.Peers[1];
        Assert.Equal(("desktop", false, false, true, 0), (other.Name, other.IsPhone, other.Online, other.Direct, other.Addresses.Count));
    }

    [Theory]
    [InlineData("""{"BackendState":"Running","Self":{"UserID":1},"User":null,"Peer":null}""")]
    [InlineData("""{"BackendState":"Running","Self":{"UserID":"1"},"User":{"1":"x"},"Peer":[]}""")]
    [InlineData("[]")]
    public void Unexpected_shapes_are_not_an_error(string output)
    {
        var status = TailscaleParser.ParseStatus(output);
        Assert.Null(status.Account);
        Assert.Empty(status.Peers);
    }

    [Fact]
    public void A_device_with_almost_nothing_is_not_an_error()
    {
        var peer = Assert.Single(TailscaleParser.ParseStatus("""{"Peer":{"nodekey:a":{}}}""").Peers);
        Assert.Equal(("", false, false), (peer.Name, peer.IsPhone, peer.Online));
        Assert.Empty(Assert.Single(TailscaleParser.ParseStatus("""{"Peer":{"nodekey:a":7}}""").Peers).Addresses);
    }

    [Theory]
    [InlineData("""{"BackendState":"NeedsLogin","Self":null,"CertDomains":null}""")]
    [InlineData("""{"BackendState":"Stopped"}""")]
    [InlineData("failed to connect to local tailscaled")]
    [InlineData("")]
    public void Not_running_is_not_signed_in(string output)
    {
        var status = TailscaleParser.ParseStatus(output);
        Assert.True(status.Installed);
        Assert.False(status.SignedIn);
        Assert.Null(status.DnsName);
    }

    [Fact]
    public void Reads_the_routes()
    {
        var routes = TailscaleParser.ParseServe(
            """
            {"TCP":{"443":{"HTTPS":true},"8443":{"HTTPS":true}},
             "Web":{"laptop.ts.net:443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:3000"}}},
                    "laptop.ts.net:8443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:47821"}}}}}
            """);
        Assert.Equal(8443, TailscaleParser.FindRoute(routes, 47821));
        Assert.Null(TailscaleParser.FindRoute(routes, 47822));
        Assert.Equal(10000, TailscaleParser.FirstFreePort(routes));
    }

    [Fact]
    public void Reads_which_ports_are_open_to_the_internet()
    {
        const string output = """
            {"Web":{"laptop.ts.net:443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:47821"}}}},
             "AllowFunnel":{"laptop.ts.net:443":true,"laptop.ts.net:8443":false}}
            """;
        Assert.Equal([443], TailscaleParser.ParseFunnel(output));
        Assert.Empty(TailscaleParser.ParseFunnel("""{"Web":{}}"""));
        Assert.Empty(TailscaleParser.ParseFunnel("No serve config"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("No serve config")]
    public void No_routes(string output)
    {
        var routes = TailscaleParser.ParseServe(output);
        Assert.Empty(routes);
        Assert.Equal(443, TailscaleParser.FirstFreePort(routes));
    }

    [Fact]
    public void Finds_the_link_that_tailscale_prints()
    {
        const string output = "Serve is not enabled on your tailnet.\nTo enable, visit:\n\n         https://login.tailscale.com/f/serve?node=abc123\n";
        Assert.Equal("https://login.tailscale.com/f/serve?node=abc123", TailscaleParser.FindConsentLink(output));
        Assert.Null(TailscaleParser.FindConsentLink("https://example.com/f/serve"));
    }
}

public class ConnectionWatchTests
{
    private const string Phone = "100.64.0.2";

    private readonly ConnectionWatch _watch = new();

    [Fact]
    public void Nothing_is_known_at_first()
    {
        Assert.Equal(ConnectionKind.Unknown, _watch.For(Phone));
        Assert.Equal(ConnectionKind.Unknown, _watch.For(null));
    }

    [Fact]
    public void A_direct_connection_is_known_at_once()
    {
        Assert.True(_watch.Update([Peer(direct: true)]));
        Assert.Equal(ConnectionKind.Direct, _watch.For(Phone));
        Assert.Equal(ConnectionKind.Direct, _watch.For("fd7a::2"));
        Assert.Equal(ConnectionKind.Unknown, _watch.For("100.64.0.9"));
        Assert.False(_watch.Update([Peer(direct: true)]));
    }

    [Fact]
    public void A_relay_is_only_believed_the_second_time()
    {
        Assert.False(_watch.Update([Peer(direct: false)]));
        Assert.Equal(ConnectionKind.Unknown, _watch.For(Phone));
        Assert.True(_watch.Update([Peer(direct: false)]));
        Assert.Equal(ConnectionKind.Relayed, _watch.For(Phone));
        Assert.False(_watch.Update([Peer(direct: false)]));

        Assert.True(_watch.Update([Peer(direct: true)]));
        Assert.Equal(ConnectionKind.Direct, _watch.For(Phone));
        _watch.Update([Peer(direct: false)]);
        Assert.Equal(ConnectionKind.Unknown, _watch.For(Phone));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Without_traffic_nothing_is_known(bool online, bool active)
    {
        _watch.Update([Peer(direct: true)]);
        Assert.True(_watch.Update([Peer(direct: true, online, active)]));
        Assert.Equal(ConnectionKind.Unknown, _watch.For(Phone));
    }

    [Fact]
    public void A_device_without_addresses_is_ignored()
    {
        Assert.False(_watch.Update([new TailscalePeer("x", "android", true, true, true, [])]));
        Assert.False(_watch.Update([]));
    }

    private static TailscalePeer Peer(bool direct, bool online = true, bool active = true) =>
        new("phone", "android", online, active, direct, [Phone, "fd7a::2"]);
}

public class SetupRunnerTests
{
    private readonly FakeStep _first = new("first");
    private readonly FakeStep _second = new("second");
    private readonly FakeStep _third = new("third");
    private readonly SetupRunner _runner;

    public SetupRunnerTests() => _runner = new SetupRunner([_first, _second, _third]);

    [Fact]
    public async Task The_dry_run_lists_everything_and_does_nothing()
    {
        _first.IsDone = true;
        var lines = await _runner.DryRunAsync();
        Assert.Equal(["[ok]    first: ready", "[to do] second: plan of second", "[to do] third: plan of third"], lines);
        Assert.Equal(0, _first.Runs + _second.Runs + _third.Runs);
    }

    [Fact]
    public async Task Installs_only_what_is_missing()
    {
        _second.IsDone = true;
        await _runner.RunAllAsync();
        Assert.Equal((1, 0, 1), (_first.Runs, _second.Runs, _third.Runs));
        Assert.True(_runner.AllDone);
    }

    [Fact]
    public async Task Running_again_does_nothing()
    {
        await _runner.RunAllAsync();
        await _runner.RunAllAsync();
        Assert.Equal((1, 1, 1), (_first.Runs, _second.Runs, _third.Runs));
    }

    [Fact]
    public async Task A_failed_step_does_not_stop_the_rest()
    {
        _first.Error = "no network";
        await _runner.RunAllAsync();
        Assert.Equal(SetupState.Failed, _runner.Status[0].State);
        Assert.Equal("no network", _runner.Status[0].Message);
        Assert.Equal(SetupState.Done, _runner.Status[2].State);
        Assert.False(_runner.AllDone);
    }

    [Fact]
    public async Task One_step_can_run_alone()
    {
        await _runner.RunOneAsync("second");
        Assert.Equal((0, 1, 0), (_first.Runs, _second.Runs, _third.Runs));
        await _runner.RunOneAsync("nope");
    }

    [Fact]
    public async Task Shows_the_progress()
    {
        _first.Gate = new TaskCompletionSource();
        var run = _runner.RunAllAsync();
        Assert.True(_runner.IsRunning);
        Assert.Equal((SetupState.Running, "working"), (_runner.Status[0].State, _runner.Status[0].Message));
        _first.Gate.SetResult();
        await run;
        Assert.False(_runner.IsRunning);
    }

    private sealed class FakeStep(string id) : ISetupStep
    {
        public bool IsDone { get; set; }
        public string? Error { get; set; }
        public int Runs { get; private set; }
        public TaskCompletionSource? Gate { get; set; }

        public string Id => id;
        public string Title => id;
        public string Plan => $"plan of {id}";

        public Task<SetupOutcome> CheckAsync(CancellationToken cancel) =>
            Task.FromResult(IsDone ? SetupOutcome.Done("ready") : SetupOutcome.Missing("missing"));

        public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
        {
            Runs++;
            report("working");
            if (Gate is not null)
            {
                await Gate.Task;
            }
            if (Error is not null)
            {
                throw new InvalidOperationException(Error);
            }
            IsDone = true;
            return SetupOutcome.Done("installed");
        }
    }
}
