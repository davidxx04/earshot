using Earshot.Core.Auth;
using Earshot.Core.Config;
using Microsoft.Extensions.Time.Testing;

namespace Earshot.Tests.Core;

public class PairingServiceTests
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddYears(50));
    private readonly PairingService _pairing;

    public PairingServiceTests() => _pairing = new PairingService(_clock);

    [Fact]
    public void A_link_works_once()
    {
        var (token, _) = _pairing.CreateLink();
        Assert.True(_pairing.RedeemLink(token));
        Assert.False(_pairing.RedeemLink(token));
    }

    [Fact]
    public void Pairing_with_one_secret_ends_the_other()
    {
        var (token, _) = _pairing.CreateLink();
        var (code, _) = _pairing.CreateCode();
        Assert.True(_pairing.RedeemLink(token));
        Assert.False(_pairing.RedeemCode(code));

        (token, _) = _pairing.CreateLink();
        (code, _) = _pairing.CreateCode();
        Assert.True(_pairing.RedeemCode(code));
        Assert.False(_pairing.RedeemLink(token));
    }

    [Fact]
    public void A_link_lasts_ten_minutes()
    {
        var (token, expires) = _pairing.CreateLink();
        Assert.Equal(_clock.GetUtcNow().AddMinutes(10), expires);
        _clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.True(_pairing.RedeemLink(token));

        (token, _) = _pairing.CreateLink();
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.False(_pairing.RedeemLink(token));
    }

    [Fact]
    public void A_new_link_replaces_the_old_one()
    {
        var (first, _) = _pairing.CreateLink();
        var (second, _) = _pairing.CreateLink();
        Assert.False(_pairing.RedeemLink(first));
        Assert.True(_pairing.RedeemLink(second));
    }

    [Fact]
    public void A_wrong_link_does_not_spend_the_good_one()
    {
        var (token, _) = _pairing.CreateLink();
        Assert.False(_pairing.RedeemLink("nope"));
        Assert.True(_pairing.RedeemLink(token));
    }

    [Fact]
    public void A_code_has_six_digits_and_works_once()
    {
        var (code, _) = _pairing.CreateCode();
        Assert.Matches("^[0-9]{6}$", code);
        Assert.True(_pairing.RedeemCode(code));
        Assert.False(_pairing.RedeemCode(code));
    }

    [Fact]
    public void A_code_lasts_five_minutes()
    {
        var (code, _) = _pairing.CreateCode();
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(_pairing.RedeemCode(code));
    }

    [Fact]
    public void Five_mistakes_kill_the_code()
    {
        var (code, _) = _pairing.CreateCode();
        for (var i = 0; i < PairingService.MaxCodeAttempts; i++)
        {
            Assert.False(_pairing.RedeemCode(Wrong(code)));
        }
        Assert.False(_pairing.RedeemCode(code));
    }

    [Fact]
    public void Four_mistakes_do_not()
    {
        var (code, _) = _pairing.CreateCode();
        for (var i = 0; i < PairingService.MaxCodeAttempts - 1; i++)
        {
            _pairing.RedeemCode(Wrong(code));
        }
        Assert.True(_pairing.RedeemCode(code));
    }

    [Fact]
    public void Nothing_works_before_creating_something()
    {
        Assert.False(_pairing.RedeemCode("000000"));
        Assert.False(_pairing.RedeemLink(""));
    }

    private static string Wrong(string code) => code == "000000" ? "000001" : "000000";
}

public sealed class DeviceRegistryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-devices-").FullName;
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddYears(50));
    private readonly ConfigStore _config;
    private readonly DeviceRegistry _devices;

    public DeviceRegistryTests()
    {
        _config = new ConfigStore(Path.Combine(_folder, "config.json"));
        _devices = new DeviceRegistry(_config, _clock);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Recognizes_its_devices()
    {
        var (device, token) = _devices.Add("My phone");
        Assert.Equal(device.Id, _devices.Validate(token)!.Id);
        Assert.Null(_devices.Validate(token + "x"));
        Assert.Null(_devices.Validate(""));
        Assert.Null(_devices.Validate(null));
    }

    [Fact]
    public void Only_the_hash_is_stored()
    {
        var (_, token) = _devices.Add("My phone");
        var file = File.ReadAllText(_config.Path);
        Assert.DoesNotContain(token, file);
        Assert.Contains(Tokens.Hash(token), file);
    }

    [Fact]
    public void The_hash_is_not_a_valid_token()
    {
        var (device, _) = _devices.Add("My phone");
        Assert.Null(_devices.Validate(device.TokenHash));
    }

    [Fact]
    public void Tokens_have_256_bits_and_never_repeat()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => Tokens.New()).ToList();
        Assert.Equal(100, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.Equal(43, t.Length)); // 32 bytes in base64url
        Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]+$", t));
    }

    [Fact]
    public void A_revoked_device_does_not_enter()
    {
        var (device, token) = _devices.Add("My phone");
        string? revoked = null;
        _devices.Revoked += id => revoked = id;
        Assert.True(_devices.Revoke(device.Id));
        Assert.Null(_devices.Validate(token));
        Assert.Equal(device.Id, revoked);
        Assert.False(_devices.Revoke(device.Id));
    }

    [Fact]
    public void Devices_survive_a_restart()
    {
        var (_, token) = _devices.Add("My phone");
        Assert.NotNull(new DeviceRegistry(new ConfigStore(_config.Path), _clock).Validate(token));
    }

    [Fact]
    public void Remembers_when_it_was_last_seen()
    {
        var (_, token) = _devices.Add("My phone");
        _clock.Advance(TimeSpan.FromHours(1));
        _devices.Validate(token);
        Assert.Equal(_clock.GetUtcNow(), _devices.List().Single().LastSeen);
    }

    [Theory]
    [InlineData(null, "Phone")]
    [InlineData("   ", "Phone")]
    [InlineData(" Pixel ", "Pixel")]
    public void Names_are_cleaned(string? name, string expected) => Assert.Equal(expected, _devices.Add(name).Device.Name);

    [Fact]
    public void Names_have_a_limit() => Assert.Equal(60, _devices.Add(new string('x', 500)).Device.Name.Length);
}

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-config-").FullName;

    private string FilePath => Path.Combine(_folder, "config.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Has_the_documented_defaults()
    {
        var config = new ConfigStore(FilePath).Read(c => c);
        Assert.Equal((47821, 47822, 8974), (config.Ports.Public, config.Ports.Admin, config.Ports.Bridge));
        Assert.True(config.Audio.SwitchOutput);
        Assert.Equal((20, 6), (config.Playback.GraceSeconds, config.Playback.ResumeWindowHours));
        Assert.True(config.Power.PreventSleep);
        Assert.False(config.Power.KeepDisplayOn);
        Assert.False(File.Exists(FilePath)); // reading writes nothing
    }

    [Fact]
    public void Saves_and_loads()
    {
        new ConfigStore(FilePath).Update(c =>
        {
            c.Playback.GraceSeconds = 33;
            c.Remote.TargetProcess = "player";
        });
        var config = new ConfigStore(FilePath).Read(c => c);
        Assert.Equal(33, config.Playback.GraceSeconds);
        Assert.Equal("player", config.Remote.TargetProcess);
    }

    [Fact]
    public void A_broken_file_is_kept_aside()
    {
        File.WriteAllText(FilePath, "{ nope");
        Assert.Equal(20, new ConfigStore(FilePath).Read(c => c.Playback.GraceSeconds));
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void Unknown_settings_are_ignored()
    {
        File.WriteAllText(FilePath, """{ "fromTheFuture": 1, "playback": { "graceSeconds": 7 } }""");
        Assert.Equal(7, new ConfigStore(FilePath).Read(c => c.Playback.GraceSeconds));
    }
}

public class LaunchCodeTests
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddYears(50));

    [Fact]
    public void A_code_opens_the_panel_once()
    {
        var codes = new LaunchCodes(_clock);
        var code = codes.Create();
        Assert.True(codes.Redeem(code));
        Assert.False(codes.Redeem(code));
        Assert.False(codes.Redeem("made-up"));
        Assert.False(codes.Redeem(null));
    }

    [Fact]
    public void A_code_expires()
    {
        var codes = new LaunchCodes(_clock);
        var code = codes.Create();
        _clock.Advance(LaunchCodes.Lifetime);
        Assert.False(codes.Redeem(code));
    }

    [Fact]
    public void Only_the_newest_codes_are_kept()
    {
        var codes = new LaunchCodes(_clock);
        var first = codes.Create();
        _clock.Advance(TimeSpan.FromSeconds(1));
        var all = Enumerable.Range(0, 20).Select(_ => codes.Create()).ToList();
        Assert.False(codes.Redeem(first));
        Assert.All(all, code => Assert.True(codes.Redeem(code)));
    }
}

public class RequestPolicyTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("same-origin", true)]
    [InlineData("same-site", false)]
    [InlineData("cross-site", false)]
    [InlineData("none", false)]
    public void Only_the_app_itself_calls_the_api(string? fetchSite, bool allowed) =>
        Assert.Equal(allowed, RequestPolicy.IsFetchSiteAllowed(fetchSite));

    [Theory]
    [InlineData(null, true)] // on this PC
    [InlineData("100.64.0.2", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("fd7a:115c:a1e0::1234", true)]
    [InlineData("203.0.113.9, 100.101.102.103", true)] // the last address is the one Tailscale adds
    [InlineData("127.0.0.1", true)]
    [InlineData("203.0.113.9", false)] // the internet, through Funnel
    [InlineData("100.101.102.103, 203.0.113.9", false)]
    [InlineData("192.168.1.20", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("nonsense", false)]
    public void Only_the_tailnet_comes_through_tailscale(string? forwardedFor, bool allowed) =>
        Assert.Equal(allowed, RequestPolicy.IsForwardedFromTailnet(forwardedFor));

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("laptop.tail1234.ts.net", true)]
    [InlineData("LAPTOP.tail1234.ts.net.", true)]
    [InlineData("evil.example", false)]
    [InlineData("other.tail1234.ts.net", false)]
    [InlineData("localhost.evil.example", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Hosts(string? host, bool allowed) => Assert.Equal(allowed, RequestPolicy.IsHostAllowed(host, ["laptop.tail1234.ts.net"]));

    [Theory]
    [InlineData("https://laptop.ts.net", "laptop.ts.net", true)]
    [InlineData("https://laptop.ts.net:8443", "laptop.ts.net:8443", true)]
    [InlineData("http://localhost:47821", "localhost:47821", true)]
    [InlineData("http://localhost:1234", "localhost:47821", false)]
    [InlineData("https://evil.example", "laptop.ts.net", false)]
    [InlineData("null", "laptop.ts.net", false)]
    [InlineData("chrome-extension://laptop.ts.net", "laptop.ts.net", false)]
    public void Origins(string origin, string host, bool allowed)
    {
        Assert.Equal(allowed, RequestPolicy.IsOriginAllowed(origin, host, required: true));
        Assert.Equal(allowed, RequestPolicy.IsOriginAllowed(origin, host, required: false));
    }

    [Fact]
    public void A_missing_origin_is_only_accepted_for_reading()
    {
        Assert.True(RequestPolicy.IsOriginAllowed(null, "localhost", required: false));
        Assert.False(RequestPolicy.IsOriginAllowed(null, "localhost", required: true));
    }
}
