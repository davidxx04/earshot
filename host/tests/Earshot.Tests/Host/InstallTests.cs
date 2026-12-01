using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Earshot.Core.Config;
using Earshot.Core.Setup;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Earshot.Host.Power;
using Earshot.Host.Setup;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Tests.Host;

/// <summary>What "Install everything" does, with everything fake: nothing is downloaded, run or registered.</summary>
public sealed class InstallTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-install-").FullName;
    private readonly FakeCommandRunner _commands = new() { Answer = _ => new CommandResult(0, "") };
    private readonly FakeAudioOutputSwitcher _output = new();
    private readonly FakeStartupRegistration _startup = new();
    private readonly FakeProgramInstaller _program = new();
    private readonly ConfigStore _config;
    private readonly SetupContext _setup;
    private bool _firewallOpen;

    public InstallTests()
    {
        var paths = new AppPaths(_folder);
        _config = new ConfigStore(paths.Config);
        var system = new SystemServices
        {
            AudioSources = new TestSourceFactory("silence"),
            Output = _output,
            Power = new FakePowerManager(),
            Startup = _startup,
            Commands = _commands,
            Program = _program,
            IsFirewallOpen = (name, program) => _firewallOpen && name == Product.Name && program == _program.Target,
        };
        _setup = new SetupContext(
            _config, paths, new FfmpegLocator(_config, paths), new Tailscale(_commands, _config, NullLogger<Tailscale>.Instance, () => null),
            new OutputSwitchService(_output, _config, NullLogger<OutputSwitchService>.Instance), system, () => 47821, Safe: false);
    }

    private string Target => _setup.Paths.Ffmpeg;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Downloads_ffmpeg_and_keeps_only_the_program()
    {
        var zip = CreateZip("ffmpeg-6.1.1-essentials_build/bin/ffmpeg.exe", "the program");
        var reports = new List<string>();
        var outcome = await Download(zip).RunAsync(reports.Add, CancellationToken.None);

        Assert.Equal(SetupOutcome.Done(Target), outcome);
        Assert.Equal("the program", File.ReadAllText(Target));
        Assert.Equal([Target], Directory.GetFiles(Path.GetDirectoryName(Target)!));
        Assert.Contains(reports, r => r.StartsWith("Downloading: 0 of 0 MB"));
    }

    [Fact]
    public async Task A_file_that_is_not_the_expected_one_is_never_used()
    {
        var zip = CreateZip("bin/ffmpeg.exe", "something else");
        var outcome = await new FfmpegDownload(Client(zip), Target).RunAsync(_ => { }, CancellationToken.None); // with the real hash
        Assert.Equal(SetupState.Failed, outcome.State);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!));
    }

    [Fact]
    public async Task Without_connection_nothing_is_left_behind()
    {
        var http = new HttpClient(new FakeHandler(() => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var outcome = await new FfmpegDownload(http, Target).RunAsync(_ => { }, CancellationToken.None);
        Assert.Equal(SetupState.Failed, outcome.State);
        Assert.Contains("could not be downloaded", outcome.Message);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Target)!));
    }

    [Theory]
    [InlineData("bin/ffplay.exe")]
    [InlineData("readme.txt")]
    public async Task A_zip_without_the_program_is_a_failure(string entry)
    {
        var outcome = await Download(CreateZip(entry, "x")).RunAsync(_ => { }, CancellationToken.None);
        Assert.Equal(SetupState.Failed, outcome.State);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task The_downloaded_file_replaces_an_older_one()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, "old");
        await Download(CreateZip("bin/ffmpeg.exe", "new")).RunAsync(_ => { }, CancellationToken.None);
        Assert.Equal("new", File.ReadAllText(Target));
    }

    [Fact]
    public async Task The_driver_is_installed_without_its_window()
    {
        var before = _output.Output;
        _output.HasCable = false;
        _commands.Answer = _ =>
        {
            // Windows makes the new device the default one.
            _output.HasCable = true;
            _output.Output = new SavedOutput("cable", "cable", "cable");
            return new CommandResult(0, "");
        };
        Assert.Equal(SetupState.Done, (await InstallCableAsync()).State);
        Assert.Equal(["elevated VBCABLE_Setup_x64 -i -h"], _commands.Commands);
        Assert.Equal(before, _output.Output);
        Assert.False(_config.Read(c => c.Setup.CableTriedSilently));
    }

    [Fact]
    public async Task If_the_driver_does_not_appear_the_next_attempt_shows_the_window()
    {
        _output.HasCable = false;
        var outcome = await InstallCableAsync();
        Assert.Equal(SetupState.NeedsUser, outcome.State);
        Assert.Contains("Restart Windows", outcome.Message);

        await InstallCableAsync();
        Assert.Equal(["elevated VBCABLE_Setup_x64 -i -h", "elevated VBCABLE_Setup_x64"], _commands.Commands);
    }

    [Fact]
    public async Task Saying_no_to_windows_does_not_count_as_an_attempt()
    {
        _output.HasCable = false;
        _commands.Answer = _ => new CommandResult(-1, "The operation was canceled by the user.");
        Assert.Equal(SetupState.Failed, (await InstallCableAsync()).State);
        Assert.False(_config.Read(c => c.Setup.CableTriedSilently));
    }

    [Fact]
    public async Task The_program_is_copied_and_windows_starts_it_from_there()
    {
        _startup.Set(true);
        var step = new ProgramStep(_setup);
        Assert.Equal(SetupState.Missing, (await step.CheckAsync(CancellationToken.None)).State);
        Assert.Equal(SetupState.Done, (await step.RunAsync((_, _) => { }, CancellationToken.None)).State);
        Assert.True(_program.IsInstalled);
        Assert.Equal(2, _startup.Changes);
    }

    [Fact]
    public void Copies_only_the_content()
    {
        var source = Path.Combine(_folder, "downloaded.exe");
        var target = Path.Combine(_folder, "installed.exe");
        File.WriteAllText(source, "program");
        File.WriteAllText(source + ":Zone.Identifier", "[ZoneTransfer]\nZoneId=3");
        File.WriteAllText(target, "older program");
        Assert.False(ProgramInstaller.HaveSameContent(source, target));

        ProgramInstaller.CopyContent(source, target);

        Assert.True(ProgramInstaller.HaveSameContent(source, target));
        Assert.False(File.Exists(target + ":Zone.Identifier"));
        Assert.False(File.Exists(target + ".new"));
    }

    [Fact]
    public void A_build_from_source_has_nothing_to_install()
    {
        var installer = new ProgramInstaller();
        Assert.True(installer.IsInstalled);
        Assert.Equal(Environment.ProcessPath, installer.Target);
    }

    [Fact]
    public void Asking_windows_about_the_session_only_reads()
    {
        // The answers depend on the PC. They just have to arrive.
        _ = WindowsSession.IsLocked();
        _ = WindowsSession.IsRestartPending();
    }

    [Fact]
    public async Task With_only_one_cable_there_is_nothing_to_do()
    {
        var step = new ExtraCableStep(_setup);
        Assert.Equal(SetupState.Done, (await step.CheckAsync(CancellationToken.None)).State);
    }

    [Fact]
    public async Task The_cable_of_16_channels_is_disabled_as_administrator()
    {
        const string id = "{0.0.0.00000000}.{0bbb5593-5603-4fec-8321-97e53ef58dcf}";
        _output.ExtraCableId = id;
        _commands.Answer = command =>
        {
            _output.ExtraCableId = null; // what Windows does
            return new CommandResult(0, "");
        };
        var step = new ExtraCableStep(_setup) { DeviceWait = TimeSpan.Zero };
        Assert.Equal(SetupState.Missing, (await step.CheckAsync(CancellationToken.None)).State);

        var outcome = await step.RunAsync((_, _) => { }, CancellationToken.None);

        Assert.Equal(SetupState.Done, outcome.State);
        Assert.Equal([$@"elevated pnputil /disable-device SWD\MMDEVAPI\{id}"], _commands.Commands);
    }

    [Fact]
    public async Task Without_its_rule_the_firewall_is_missing_and_looking_runs_nothing()
    {
        var outcome = await new FirewallStep(_setup).CheckAsync(CancellationToken.None);
        Assert.Equal(SetupState.Missing, outcome.State);
        Assert.Empty(_commands.Commands);
    }

    [Fact]
    public async Task The_firewall_lets_in_only_this_program_and_only_udp()
    {
        var program = _setup.System.Program.Target;
        _commands.Answer = _ =>
        {
            _firewallOpen = true; // what Windows does
            return new CommandResult(0, "Ok.");
        };

        var outcome = await new FirewallStep(_setup).RunAsync((_, _) => { }, CancellationToken.None);

        Assert.Equal(SetupState.Done, outcome.State);
        Assert.Equal(
            [$"elevated netsh advfirewall firewall add rule name={Product.Name} dir=in action=allow program={program} protocol=UDP enable=yes profile=any"],
            _commands.Commands);
    }

    private Task<SetupOutcome> InstallCableAsync() =>
        new AudioCableStep(_setup) { DeviceWait = TimeSpan.Zero }.InstallAsync(@"C:\nowhere\VBCABLE_Setup_x64.exe", _ => { }, CancellationToken.None);

    private FfmpegDownload Download(byte[] zip) => new(Client(zip), Target) { ExpectedHash = Convert.ToHexString(SHA256.HashData(zip)) };

    private static HttpClient Client(byte[] content) =>
        new(new FakeHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }));

    private static byte[] CreateZip(string entry, string content)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }
        return stream.ToArray();
    }

    private sealed class FakeHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(FfmpegDownload.Address, request.RequestUri!.ToString());
            return Task.FromResult(answer());
        }
    }
}
