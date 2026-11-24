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

    /// <summary>Which addresses covers may come from. Null means "public ones only".</summary>
    public Func<System.Net.IPAddress, bool>? IsCoverAddressAllowed { get; init; }

    /// <summary>Finds tailscale.exe. Null means "look in the usual places".</summary>
    public Func<string?>? FindTailscale { get; init; }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public static SystemServices Create(HostOptions options, ILoggerFactory loggers)
    {
        IAudioSourceFactory sources = options.TestSource is { } test
            ? new TestSourceFactory(test)
            : new WasapiSourceFactory(loggers.CreateLogger<WasapiSourceFactory>());
        return options.Safe ? CreateSafe(sources) : new SystemServices
        {
            AudioSources = sources,
            Output = new AudioOutputSwitcher(loggers.CreateLogger<AudioOutputSwitcher>()),
            Power = new PowerManager(),
            Startup = new StartupRegistration(),
            Commands = new CommandRunner(),
        };
    }

    public static SystemServices CreateSafe(IAudioSourceFactory sources) => new()
    {
        AudioSources = sources,
        Output = new FakeAudioOutputSwitcher(),
        Power = new FakePowerManager(),
        Startup = new FakeStartupRegistration(),
        Commands = new FakeCommandRunner(),
        FindTailscale = () => null,
    };
}
