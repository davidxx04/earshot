using System.IO.Compression;
using System.Text.RegularExpressions;
using Earshot.Core.Config;
using Earshot.Core.Setup;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Setup;

/// <summary>What the steps need. It can be built without a running host, for the dry run.</summary>
internal sealed record SetupContext(
    ConfigStore Config, AppPaths Paths, FfmpegLocator Ffmpeg, Tailscale Tailscale, OutputSwitchService Output, SystemServices System, Func<int> PublicPort,
    bool Safe)
{
    /// <summary>Only reads: no servers, no files and no changes.</summary>
    public static SetupContext ForDryRun(HostOptions options, ILoggerFactory loggers)
    {
        var paths = new AppPaths(options.DataDirectory);
        var config = new ConfigStore(paths.Config);
        var system = SystemServices.Create(options, loggers);
        return new SetupContext(
            config,
            paths,
            new FfmpegLocator(config, paths),
            new Tailscale(system.Commands, config, loggers.CreateLogger<Tailscale>(), system.FindTailscale),
            new OutputSwitchService(system.Output, config, loggers.CreateLogger<OutputSwitchService>()),
            system,
            () => options.PublicPort ?? config.Read(c => c.Ports.Public),
            options.Safe);
    }
}

/// <summary>The steps of "Install everything", in order.</summary>
internal static class SetupSteps
{
    public static IReadOnlyList<ISetupStep> Create(SetupContext setup) =>
    [
        new ProgramStep(setup),
        new FfmpegStep(setup),
        new StartupStep(setup),
        new FirewallStep(setup),
        new AudioCableStep(setup),
        new ExtraCableStep(setup),
    ];

    /// <summary>winget with the options that avoid questions.</summary>
    public static Task<CommandResult> WingetInstallAsync(ICommandRunner commands, string id) => commands.RunAsync(
        "winget", ["install", "--id", id, "-e", "--accept-package-agreements", "--accept-source-agreements"], TimeSpan.FromMinutes(15));
}

internal sealed class ProgramStep(SetupContext setup) : ISetupStep
{
    public string Id => "program";
    public string Title => "Earshot";
    public string Plan => $"Copy this program to {setup.System.Program.Target} and add it to the Start menu";

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.System.Program.IsInstalled ? SetupOutcome.Done(setup.System.Program.Target) : SetupOutcome.Missing("Running from another folder"));

    public Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        report("Copying");
        setup.System.Program.Install();
        if (setup.System.Startup.IsEnabled)
        {
            setup.System.Startup.Set(true); // from its new place
        }
        return CheckAsync(cancel);
    }
}

internal sealed class FfmpegStep(SetupContext setup) : ISetupStep
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(20);

    public string Id => "ffmpeg";
    public string Title => "FFmpeg";
    public string Plan => $"Download {FfmpegDownload.Address}, check its SHA-256 and extract ffmpeg.exe to {setup.Paths.Ffmpeg}";

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.Ffmpeg.Find() is { } path ? SetupOutcome.Done(path) : SetupOutcome.Missing("Not installed"));

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        if (setup.Safe)
        {
            return SetupOutcome.Failed("Not available in safe mode");
        }
        report("Downloading");
        using var http = new HttpClient { Timeout = DownloadTimeout };
        return await new FfmpegDownload(http, setup.Paths.Ffmpeg).RunAsync(message => report(message), cancel);
    }
}

internal sealed class TailscaleInstallStep(SetupContext setup) : ISetupStep
{
    public string Id => "tailscale";
    public string Title => "Tailscale";
    public string Plan => "Install Tailscale.Tailscale with winget";

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.Tailscale.FindExe() is { } path ? SetupOutcome.Done(path) : SetupOutcome.Missing("Not installed"));

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        report("Installing with winget. Accept the Windows prompt.");
        var result = await SetupSteps.WingetInstallAsync(setup.System.Commands, "Tailscale.Tailscale");
        var check = await CheckAsync(cancel);
        return check.State == SetupState.Done ? check : SetupOutcome.Failed(result.Output.Trim().Split('\n')[^1].Trim());
    }
}

internal sealed class TailscaleSignInStep(SetupContext setup) : ISetupStep
{
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    public string Id => "tailscale-sign-in";
    public string Title => "Tailscale session";
    public string Plan => "Run \"tailscale up\", which opens the browser to sign in, and wait";

    public async Task<SetupOutcome> CheckAsync(CancellationToken cancel)
    {
        var status = await setup.Tailscale.ReadStatusAsync();
        return status switch
        {
            { Installed: false } => SetupOutcome.Missing("Tailscale is not installed yet"),
            { SignedIn: false } => SetupOutcome.Missing("Not signed in"),
            _ => SetupOutcome.Done(status.DnsName ?? "Signed in"),
        };
    }

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        if (setup.Tailscale.FindExe() is not { } exe)
        {
            return SetupOutcome.Failed("Tailscale is not installed");
        }
        report("Sign in in the browser window that opens");
        string? opened = null;
        await setup.System.Commands.RunAsync(exe, ["up"], SignInTimeout, stopWhen: output =>
        {
            // It opens the browser by itself on most PCs. If it only prints the link, open it here.
            if (opened is null && TailscaleParser.FindConsentLink(output) is { } link)
            {
                opened = link;
                setup.System.Commands.Open(link);
            }
            return false;
        });
        var check = await CheckAsync(cancel);
        return check.State == SetupState.Done ? check : SetupOutcome.NeedsUser("Sign in to Tailscale and try again", opened);
    }
}

internal sealed class StartupStep(SetupContext setup) : ISetupStep
{
    public string Id => "startup";
    public string Title => "Start with Windows";
    public string Plan => "Add Earshot to the Run key of this Windows user (no administrator rights)";

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.System.Startup.IsEnabled ? SetupOutcome.Done("Enabled") : SetupOutcome.Missing("Not enabled"));

    public Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        setup.System.Startup.Set(true);
        return CheckAsync(cancel);
    }
}

/// <summary>
/// The virtual audio cable is not in winget. It is downloaded from its official site, and its installer is run as administrator
/// only if it is signed by its author.
/// </summary>
internal sealed partial class AudioCableStep(SetupContext setup) : ISetupStep
{
    private const string Page = "https://vb-audio.com/Cable/";
    private const long MaxDownloadBytes = 50 * 1024 * 1024;

    /// <summary>Install, without its window. Windows still asks whether to trust the driver.</summary>
    private static readonly string[] SilentArguments = ["-i", "-h"];

    private static readonly TimeSpan SilentTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromMinutes(15);

    public string Id => "cable";
    public string Title => "Virtual audio cable";
    public string Plan => "Download VB-CABLE from vb-audio.com, check its signature and run its installer as administrator";

    /// <summary>How long to wait for the device after the installer ends.</summary>
    public TimeSpan DeviceWait { get; init; } = TimeSpan.FromSeconds(10);

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.Output.HasCable ? SetupOutcome.Done("CABLE Input found") : SetupOutcome.Missing("Not installed. The speakers of the PC would sound too."));

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        if (setup.Safe)
        {
            return SetupOutcome.Failed("Not available in safe mode");
        }
        var folder = Path.Combine(Path.GetTempPath(), "earshot-cable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        report("Downloading from vb-audio.com");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = MaxDownloadBytes };
        var url = NewestPack(await http.GetStringAsync(Page, cancel));
        if (url is null)
        {
            return SetupOutcome.NeedsUser("Download it by hand, install it and come back", Page);
        }
        var zip = Path.Combine(folder, "cable.zip");
        await File.WriteAllBytesAsync(zip, await http.GetByteArrayAsync(url, cancel), cancel);
        await ZipFile.ExtractToDirectoryAsync(zip, folder, cancel);

        var installer = Path.Combine(folder, "VBCABLE_Setup_x64.exe");
        if (!Authenticode.IsSignedBy(installer, "BUREL VINCENT", "VB-AUDIO"))
        {
            return SetupOutcome.NeedsUser("The downloaded installer is not signed by its author, so it was not run. Install it by hand.", Page);
        }
        return await InstallAsync(installer, message => report(message), cancel);
    }

    /// <summary>Without its window the first time. If the cable does not appear even after a restart, the next time with it.</summary>
    internal async Task<SetupOutcome> InstallAsync(string installer, Action<string> report, CancellationToken cancel)
    {
        var silent = !setup.Config.Read(c => c.Setup.CableTriedSilently);
        // Windows often makes a device that has just been installed the default one. It should not be.
        var output = setup.System.Output.GetDefaults();
        report(silent ? "Accept the Windows prompts" : "Accept the Windows prompt and press \"Install Driver\" in the window that opens");
        var result = await setup.System.Commands.RunElevatedAsync(installer, silent ? SilentArguments : [], silent ? SilentTimeout : WindowTimeout);
        if (!result.Ok)
        {
            return SetupOutcome.Failed(result.Output);
        }
        var found = await WaitForDeviceAsync(cancel);
        if (output is not null)
        {
            setup.System.Output.SetDefaults(output);
        }
        setup.Config.Update(c => c.Setup.CableTriedSilently = silent && !found);
        return found
            ? await CheckAsync(cancel)
            : SetupOutcome.NeedsUser(
                "Restart Windows to finish installing the driver. Earshot will open this assistant again. " +
                "If the cable is still missing after that, do this step again.");
    }

    private async Task<bool> WaitForDeviceAsync(CancellationToken cancel)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!setup.Output.HasCable)
        {
            if (TimeProvider.System.GetElapsedTime(started) >= DeviceWait)
            {
                return false;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancel);
        }
        return true;
    }

    /// <summary>Link to the pack with the highest number in the download page.</summary>
    internal static string? NewestPack(string html) => PackLink().Matches(html)
        .OrderByDescending(m => int.Parse(m.Groups[1].ValueSpan))
        .Select(m => m.Value)
        .FirstOrDefault();

    [GeneratedRegex(@"https://download\.vb-audio\.com/Download_CABLE/VBCABLE_Driver_Pack(\d{1,6})\.zip")]
    private static partial Regex PackLink();
}

/// <summary>
/// The cable also installs "CABLE In 16ch", the same cable for programs with many channels. Earshot does not use it, and two
/// cables in the list of outputs of Windows only confuse, so it is disabled, as the sound settings would do.
/// </summary>
internal sealed class ExtraCableStep(SetupContext setup) : ISetupStep
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public string Id => "cable16";
    public string Title => "Only one cable";
    public string Plan => "Disable \"CABLE In 16ch\", a second entry of the cable that Earshot does not use (pnputil, as administrator)";

    /// <summary>How long Windows may take to say that the device is disabled.</summary>
    public TimeSpan DeviceWait { get; init; } = TimeSpan.FromSeconds(5);

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.Output.ExtraCableId is null ? SetupOutcome.Done("Only CABLE Input") : SetupOutcome.Missing("CABLE In 16ch is in the list of outputs too"));

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        if (setup.Safe)
        {
            return SetupOutcome.Failed("Not available in safe mode");
        }
        if (setup.Output.ExtraCableId is not { } id)
        {
            return await CheckAsync(cancel);
        }
        report("Accept the Windows prompt");
        var result = await setup.System.Commands.RunElevatedAsync("pnputil.exe", ["/disable-device", DeviceInstance(id)], Timeout);
        if (!result.Ok)
        {
            return SetupOutcome.Failed(result.Output);
        }
        var started = TimeProvider.System.GetTimestamp();
        while (setup.Output.ExtraCableId is not null && TimeProvider.System.GetElapsedTime(started) < DeviceWait)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancel);
        }
        return await CheckAsync(cancel);
    }

    /// <summary>Each output of Windows is also a device of its own, under this name.</summary>
    internal static string DeviceInstance(string endpointId) => $@"SWD\MMDEVAPI\{endpointId}";
}

internal sealed class ServeRouteStep(SetupContext setup) : ISetupStep
{
    public string Id => "serve";
    public string Title => "Remote access";
    public string Plan => $"Run \"tailscale serve --bg --https=443 http://127.0.0.1:{setup.PublicPort()}\" (only inside your tailnet)";

    public async Task<SetupOutcome> CheckAsync(CancellationToken cancel)
    {
        var status = await setup.Tailscale.ReadStatusAsync();
        if (!status.SignedIn)
        {
            return SetupOutcome.Missing("Needs a Tailscale session");
        }
        return await setup.Tailscale.FindRouteAsync(setup.PublicPort()) is { } port
            ? SetupOutcome.Done(setup.Tailscale.PublicUrl(port) ?? "Ready")
            : SetupOutcome.Missing("Route not created");
    }

    /// <summary>Time to enable Serve in the page of Tailscale, which opens by itself.</summary>
    private static readonly TimeSpan ConsentWait = TimeSpan.FromMinutes(10);

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        report("Creating the route");
        var outcome = await setup.Tailscale.CreateRouteAsync(setup.PublicPort(), ConsentWait, report);
        if (outcome.State != SetupState.Done)
        {
            return outcome;
        }
        var check = await CheckAsync(cancel);
        if (check.State == SetupState.Done && !setup.Safe)
        {
            // Tailscale gets the HTTPS certificate on the first visit, and that can take long enough for the phone to give up.
            report("Getting the HTTPS certificate");
            await WarmUpAsync(check.Message, cancel);
        }
        return check;
    }

    private static async Task WarmUpAsync(string url, CancellationToken cancel)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            using var response = await http.GetAsync(url, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // The phone will try again anyway.
        }
    }
}

/// <summary>
/// Phones connect straight to this PC, so the Windows firewall has to let their packets in: UDP, and only for this program.
/// Without the rule, Windows asks the first time a phone connects, when nobody is at the PC to answer.
/// </summary>
internal sealed class FirewallStep(SetupContext setup) : ISetupStep
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public string Id => "firewall";
    public string Title => "Phones can connect";
    public string Plan => $"Let the connections of the phones reach {Product.Name} through the Windows firewall (netsh, as administrator)";

    private string Program => setup.System.Program.Target;

    public Task<SetupOutcome> CheckAsync(CancellationToken cancel) => Task.FromResult(
        setup.System.IsFirewallOpen(Product.Name, Program)
            ? SetupOutcome.Done("Phones can reach this PC")
            : SetupOutcome.Missing("Windows would ask the first time a phone connects"));

    public async Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel)
    {
        if (setup.Safe)
        {
            return SetupOutcome.Failed("Not available in safe mode");
        }
        report("Accept the Windows prompt");
        var result = await setup.System.Commands.RunElevatedAsync("netsh.exe", Rule(Program), Timeout);
        return result.Ok ? await CheckAsync(cancel) : SetupOutcome.Failed(result.Output);
    }

    internal static string[] Rule(string program) =>
        ["advfirewall", "firewall", "add", "rule", $"name={Product.Name}", "dir=in", "action=allow", $"program={program}", "protocol=UDP", "enable=yes", "profile=any"];
}
