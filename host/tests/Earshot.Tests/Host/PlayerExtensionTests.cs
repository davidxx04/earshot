using System.Text;
using Earshot.Core.Setup;
using Earshot.Core.Update;
using Earshot.Host.Infrastructure;
using Earshot.Host.Setup;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Tests.Host;

/// <summary>Against a GitHub of our own on loopback, a Spicetify folder in a temporary folder, and commands that never run.</summary>
public sealed class PlayerExtensionInstallerTests : IAsyncLifetime
{
    private const string Spicetify = @"C:\nowhere\spicetify.exe";
    private static readonly (string Private, string Public) Keys = ReleaseSignature.CreateKeys();

    private readonly string _data = Directory.CreateTempSubdirectory("earshot-spicetify-").FullName;
    private readonly FakeCommandRunner _commands = new() { Answer = _ => new CommandResult(0, "") };
    private WebApplication _github = null!;
    private byte[] _script = Encoding.UTF8.GetBytes("// the extension");
    private string _signature = "";
    private int _requests;
    private bool _connected;

    private string Installed => Path.Combine(_data, "Extensions", PlayerExtension.FileName);

    public async Task InitializeAsync()
    {
        _signature = ReleaseSignature.Sign(new MemoryStream(_script), Keys.Private);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _github = builder.Build();
        _github.MapGet($"/repos/{PlayerExtension.Repository}/releases/latest", (HttpContext context) =>
        {
            Interlocked.Increment(ref _requests);
            var url = $"http://{context.Request.Host}/download";
            return Results.Json(new
            {
                tag_name = "v1.0.0",
                assets = new[]
                {
                    new { name = "earshot.js", browser_download_url = $"{url}/earshot.js" },
                    new { name = "earshot.js.sig", browser_download_url = $"{url}/earshot.js.sig" },
                },
            });
        });
        _github.MapGet("/download/earshot.js", () => Results.Bytes(_script, "text/javascript"));
        _github.MapGet("/download/earshot.js.sig", () => Results.Text(_signature));
        await _github.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _github.DisposeAsync();
        Directory.Delete(_data, recursive: true);
    }

    private PlayerExtensionInstaller Create(string? spicetify = Spicetify, string? data = "") => new(
        new ExtensionSetup(() => spicetify, data == "" ? _data : data, new Uri(_github.Urls.First() + "/"), [Keys.Public], () => _connected),
        _commands,
        NullLogger.Instance);

    private void WriteConfig(string extensions) =>
        File.WriteAllText(Path.Combine(_data, "config-xpui.ini"), $"[AdditionalOptions]\nextensions = {extensions}\n");

    [Fact]
    public async Task Installs_the_signed_extension_turns_off_the_stock_one_and_applies()
    {
        WriteConfig("webnowplaying.js|other.js");
        using var installer = Create();
        Assert.True(installer.Status.Available);
        Assert.False(installer.Status.Installed);

        var status = await installer.InstallAsync();

        Assert.Equal(ExtensionState.Installed, status.State);
        Assert.Null(status.Error);
        Assert.Equal("// the extension", File.ReadAllText(Installed));
        Assert.Equal(
            ["spicetify config extensions webnowplaying.js-", "spicetify config extensions earshot.js", "spicetify apply"],
            _commands.Commands);
    }

    [Fact]
    public async Task When_it_is_already_on_it_is_only_replaced_and_applied()
    {
        WriteConfig("earshot.js");
        using var installer = Create();
        Assert.True(installer.Status.Installed);
        Assert.True(installer.IsInstalledOrConnected);

        Assert.Equal(ExtensionState.Installed, (await installer.InstallAsync()).State);
        Assert.Equal(["spicetify apply"], _commands.Commands);
    }

    [Fact]
    public async Task A_download_with_another_signature_is_never_written_or_applied()
    {
        _script = Encoding.UTF8.GetBytes("// somebody else's code");
        using var installer = Create();

        var status = await installer.InstallAsync();

        Assert.Equal(ExtensionState.Failed, status.State);
        Assert.Contains("signature", status.Error);
        Assert.False(File.Exists(Installed));
        Assert.Empty(_commands.Commands);
    }

    [Fact]
    public async Task When_spicetify_fails_its_last_line_is_shown()
    {
        _commands.Answer = command => command == "spicetify apply"
            ? new CommandResult(1, "\u001b[33mwarn\u001b[0m Something\n\u001b[31merror\u001b[0m The player version changed, run spicetify backup apply\n")
            : new CommandResult(0, "");
        using var installer = Create();

        var status = await installer.InstallAsync();

        Assert.Equal(ExtensionState.Failed, status.State);
        Assert.Equal("spicetify apply: error The player version changed, run spicetify backup apply", status.Error);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(Spicetify, null)]
    public async Task Without_spicetify_nothing_is_asked_or_run(string? spicetify, string? data)
    {
        using var installer = Create(spicetify, data);
        Assert.False(installer.Status.Available);

        var status = await installer.InstallAsync();

        Assert.Equal(ExtensionState.Failed, status.State);
        Assert.Equal(0, _requests);
        Assert.Empty(_commands.Commands);
    }

    [Fact]
    public void A_connected_extension_counts_as_installed_for_the_phone()
    {
        using var installer = Create();
        Assert.False(installer.IsInstalledOrConnected);
        _connected = true;
        Assert.True(installer.IsInstalledOrConnected);
        Assert.True(installer.Status.Connected);
    }

    [Fact]
    public async Task The_change_of_the_config_is_seen_at_once()
    {
        WriteConfig("other.js");
        using var installer = Create();
        Assert.False(installer.Status.Installed);
        await Task.Delay(20);
        WriteConfig("other.js|earshot.js");
        File.SetLastWriteTimeUtc(Path.Combine(_data, "config-xpui.ini"), DateTime.UtcNow.AddSeconds(1));
        Assert.True(installer.Status.Installed);
    }
}
