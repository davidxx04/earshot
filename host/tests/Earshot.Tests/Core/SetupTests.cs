using Earshot.Core.Setup;

namespace Earshot.Tests.Core;

public class TailscaleParserTests
{
    [Fact]
    public void Reads_the_status()
    {
        var status = TailscaleParser.ParseStatus(
            """{"BackendState":"Running","Self":{"DNSName":"laptop.tail1234.ts.net."},"CertDomains":["laptop.tail1234.ts.net"]}""");
        Assert.Equal(new TailscaleStatus(true, true, "laptop.tail1234.ts.net", true), status);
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

        public async Task<SetupOutcome> RunAsync(Action<string> report, CancellationToken cancel)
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
