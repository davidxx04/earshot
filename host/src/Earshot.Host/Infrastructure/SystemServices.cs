using Earshot.Host.Audio;
using Earshot.Host.Power;
using Earshot.Host.Setup;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Infrastructure;

/// <summary>
/// Everything that can change something outside of Earshot, in one place. Tests and --safe use the fake set, so
/// nothing on the PC is ever touched.
/// </summary>
public sealed class SystemServices
{
    public required IAudioSourceFactory AudioSources { get; init; }
    public required IAudioOutputSwitcher Output { get; init; }
    public required IPowerManager Power { get; init; }
    public required IStartupRegistration Startup { get; init; }
    public required ICommandRunner Commands { get; init; }
    public required IProgramInstaller Program { get; init; }

    /// <summary>Whether Windows is showing its lock screen.</summary>
    public Func<bool> IsSessionLocked { get; init; } = () => false;

    /// <summary>Whether an update of Windows is waiting for a restart.</summary>
    public Func<bool> IsRestartPending { get; init; } = () => false;

    /// <summary>Which addresses covers may come from. Null means "public ones only".</summary>
    public Func<System.Net.IPAddress, bool>? IsCoverAddressAllowed { get; init; }

    /// <summary>Finds tailscale.exe. Null means "look in the usual places".</summary>
    public Func<string?>? FindTailscale { get; init; }

    /// <summary>Finds spicetify.exe, which installs the player extension. Only the real set looks for it.</summary>
    public Func<string?> FindSpicetify { get; init; } = () => null;

    /// <summary>The config and extensions folder of Spicetify. Null: never looked at.</summary>
    public string? SpicetifyData { get; init; }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public static SystemServices Create(HostOptions options, ILoggerFactory loggers)
    {
        IAudioSourceFactory sources = options.TestSource is { } test
            ? new TestSourceFactory(test)
            : new WasapiSourceFactory(loggers.CreateLogger<WasapiSourceFactory>());
        if (options.Safe)
        {
            return CreateSafe(sources);
        }
        var program = new ProgramInstaller();
        return new SystemServices
        {
            AudioSources = sources,
            Output = new AudioOutputSwitcher(loggers.CreateLogger<AudioOutputSwitcher>()),
            Power = new PowerManager(),
            Startup = new StartupRegistration(program),
            Commands = new CommandRunner(),
            Program = program,
            IsSessionLocked = WindowsSession.IsLocked,
            IsRestartPending = WindowsSession.IsRestartPending,
            FindSpicetify = ExtensionSetup.FindInUsualPlaces,
            SpicetifyData = ExtensionSetup.DefaultDataFolder,
        };
    }

    public static SystemServices CreateSafe(IAudioSourceFactory sources) => new()
    {
        AudioSources = sources,
        Output = new FakeAudioOutputSwitcher(),
        Power = new FakePowerManager(),
        Startup = new FakeStartupRegistration(),
        Commands = new FakeCommandRunner(),
        Program = new FakeProgramInstaller(),
        FindTailscale = () => null,
    };
}
