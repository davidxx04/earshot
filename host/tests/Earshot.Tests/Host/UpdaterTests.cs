using System.Text;
using Earshot.Core.Config;
using Earshot.Core.Update;
using Earshot.Host.Setup;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Tests.Host;

/// <summary>Against a GitHub of our own on loopback, and an "installed exe" that is a text file in a temporary folder.</summary>
public sealed class UpdaterTests : IAsyncLifetime
{
    private static readonly (string Private, string Public) Keys = ReleaseSignature.CreateKeys();

    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-update-").FullName;
    private readonly List<string> _started = [];
    private WebApplication _github = null!;
    private int _downloads;
    private byte[] _newExe = Encoding.UTF8.GetBytes("version 9");
    private string _signature = "";
    private string _tag = "v9.0.0";
    private Version _inside = new(9, 0, 0, 0);
    private bool _idle = true;
    private bool _startWorks = true;

    private string Exe => Path.Combine(_folder, "Earshot.exe");

    public async Task InitializeAsync()
    {
        File.WriteAllText(Exe, "version 0.2");
        _signature = ReleaseSignature.Sign(new MemoryStream(_newExe), Keys.Private);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _github = builder.Build();
        _github.MapGet("/repos/someone/earshot/releases/latest", (HttpContext context) =>
        {
            var url = $"http://{context.Request.Host}/download";
            return Results.Json(new
            {
                tag_name = _tag,
                assets = new[]
                {
                    new { name = "Earshot.exe", browser_download_url = $"{url}/Earshot.exe" },
                    new { name = "Earshot.exe.sig", browser_download_url = $"{url}/Earshot.exe.sig" },
                },
            });
        });
        _github.MapGet("/download/Earshot.exe", () =>
        {
            Interlocked.Increment(ref _downloads);
            return Results.Bytes(_newExe, "application/octet-stream");
        });
        _github.MapGet("/download/Earshot.exe.sig", () => Results.Text(_signature));
        await _github.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _github.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private Updater Create(bool canInstall = true)
    {
        var config = new ConfigStore(Path.Combine(_folder, "config.json"));
        config.Update(c => c.Updates.Repository = "someone/earshot");
        var setup = new UpdaterSetup(
            Exe, canInstall, new Version(0, 2, 0, 0), new Uri(_github.Urls.First() + "/"), [Keys.Public],
            _ => _inside,
            path =>
            {
                _started.Add(path);
                return _startWorks;
            });
        return new Updater(setup, config, () => _idle, TimeProvider.System, NullLogger.Instance);
    }

    [Fact]
    public async Task Installs_a_signed_new_version_and_asks_to_restart()
    {
        await using var updater = Create();
        var restart = false;
        updater.RestartRequested += () => restart = true;

        var status = await updater.CheckNowAsync();

        Assert.Equal(UpdateState.Installing, status.State);
        Assert.Equal("9.0.0", status.Latest);
        Assert.True(restart);
        Assert.Equal("version 9", File.ReadAllText(Exe));
        Assert.Equal("version 0.2", File.ReadAllText(Exe + ".old"));
        Assert.Equal([Exe], _started);
    }

    [Fact]
    public async Task Waits_until_nobody_listens()
    {
        _idle = false;
        await using var updater = Create();
        Assert.Equal(UpdateState.Ready, (await updater.CheckNowAsync()).State);
        Assert.Equal("version 0.2", File.ReadAllText(Exe));
        Assert.Empty(_started);

        _idle = true;
        await updater.TryInstallAsync();
        Assert.Equal("version 9", File.ReadAllText(Exe));
        Assert.True(updater.IsRestartRequested);
    }

    [Fact]
    public async Task A_wrong_signature_is_never_installed()
    {
        _signature = ReleaseSignature.Sign(new MemoryStream(Encoding.UTF8.GetBytes("something else")), Keys.Private);
        await using var updater = Create();

        var status = await updater.CheckNowAsync();

        Assert.Equal(UpdateState.Failed, status.State);
        Assert.Contains("signature", status.Error);
        Assert.Equal("version 0.2", File.ReadAllText(Exe));
        Assert.False(File.Exists(Exe + ".new"));
        Assert.Empty(_started);
    }

    [Fact]
    public async Task A_file_whose_version_is_not_the_published_one_is_refused()
    {
        _inside = new Version(0, 1, 0, 0); // an old signed version served as a new one
        await using var updater = Create();
        Assert.Equal(UpdateState.Failed, (await updater.CheckNowAsync()).State);
        Assert.Equal("version 0.2", File.ReadAllText(Exe));
    }

    [Theory]
    [InlineData("v0.2.0")]
    [InlineData("v0.1.5")]
    public async Task Nothing_is_downloaded_when_it_is_up_to_date(string tag)
    {
        _tag = tag;
        await using var updater = Create();
        Assert.Equal(UpdateState.UpToDate, (await updater.CheckNowAsync()).State);
        Assert.Equal(0, _downloads);
    }

    [Fact]
    public async Task With_nothing_published_it_is_up_to_date()
    {
        var config = new ConfigStore(Path.Combine(_folder, "config.json"));
        config.Update(c => c.Updates.Repository = "someone/nothing-yet");
        var setup = new UpdaterSetup(Exe, true, new Version(0, 2, 0, 0), new Uri(_github.Urls.First() + "/"), [Keys.Public], _ => _inside, _ => true);
        await using var updater = new Updater(setup, config, () => true, TimeProvider.System, NullLogger.Instance);
        Assert.Equal(UpdateState.UpToDate, (await updater.CheckNowAsync()).State);
    }

    [Fact]
    public async Task If_the_new_version_cannot_start_the_old_one_stays()
    {
        _startWorks = false;
        await using var updater = Create();
        var status = await updater.CheckNowAsync();
        Assert.Equal(UpdateState.Failed, status.State);
        Assert.Equal("version 0.2", File.ReadAllText(Exe));
        Assert.False(updater.IsRestartRequested);
    }

    [Fact]
    public async Task A_copy_that_is_not_the_installed_one_never_updates()
    {
        await using var updater = Create(canInstall: false);
        Assert.Equal(UpdateState.Off, (await updater.CheckNowAsync()).State);
        Assert.Equal(0, _downloads);
    }

    [Fact]
    public void The_new_version_removes_the_old_exe()
    {
        File.WriteAllText(Exe + ".old", "old");
        Updater.RemoveOld(Exe);
        Assert.False(File.Exists(Exe + ".old"));
    }
}
