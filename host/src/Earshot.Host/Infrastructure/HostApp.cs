using Earshot.Core.Auth;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Core.Playback;
using Earshot.Core.Setup;
using Earshot.Host.Audio;
using Earshot.Host.Media;
using Earshot.Host.Power;
using Earshot.Host.Remote;
using Earshot.Host.Setup;
using Earshot.Host.Web;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Infrastructure;

/// <summary>Builds every piece, connects them, and starts and stops them in order.</summary>
public sealed class HostApp : IAsyncDisposable
{
    private readonly FileLoggerProvider _log;
    private readonly PowerService _power;
    private readonly SystemMediaController? _systemMedia;
    private readonly PlayerBridge? _bridge;
    private readonly CoverCache _libraryPictures;
    private readonly PublicServer _public;
    private readonly AdminServer _admin;
    /// <summary>With a phone connected, so that it soon knows how. The rest of the time, one of each few is enough.</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(20);

    private const int IdleRefreshes = 3;

    private readonly Timer _refresh;
    private int _refreshes;
    private volatile bool _restartPending;
    private int _disposed;

    public HostApp(HostOptions options, SystemServices? system = null)
    {
        Options = options;
        Paths = new AppPaths(options.DataDirectory);
        _log = new FileLoggerProvider(Paths.Logs);
        Loggers = LoggerFactory.Create(logging => logging.AddProvider(_log)
            .AddFilter("Microsoft", LogLevel.Warning)
            .SetMinimumLevel(LogLevel.Information));
        System = system ?? SystemServices.Create(options, Loggers);
        Clock = System.Clock;
        Config = new ConfigStore(Paths.Config);
        var ports = Config.Read(c => c.Ports);

        Ffmpeg = new FfmpegLocator(Config, Paths);
        Devices = new DeviceRegistry(Config, Clock);
        Pairing = new PairingService(Clock);
        Listeners = new ListenerTracker();
        Covers = new CoverCache(Loggers.CreateLogger<CoverCache>(), System.IsCoverAddressAllowed);
        Audio = new AudioHub(System.AudioSources, Ffmpeg, Clock, Loggers.CreateLogger<AudioHub>(), () => Config.Read(c => c.Audio.AutoLevel));
        Output = new OutputSwitchService(System.Output, Config, Loggers.CreateLogger<OutputSwitchService>());
        _power = new PowerService(System.Power, Config);

        // Media: the bridge is in charge while a player is connected to it, and the Windows controls the rest of the time.
        var controllers = new List<IMediaController>();
        var bridgePort = options.BridgePort ?? ports.Bridge;
        if (bridgePort != 0 && Config.Read(c => c.Bridge.Enabled))
        {
            _bridge = new PlayerBridge(bridgePort, Config, Covers, Clock, Loggers);
            controllers.Add(_bridge);
        }
        if (options.FakeMedia)
        {
            var fake = new FakeMediaController(Covers, Clock);
            controllers.Add(fake);
            MediaSessions = fake;
            PlayerApps = fake;
        }
        else
        {
            _systemMedia = new SystemMediaController(Config, Covers, Loggers.CreateLogger<SystemMediaController>());
            controllers.Add(_systemMedia);
            MediaSessions = _systemMedia;
            PlayerApps = _systemMedia;
        }
        Media = new MediaRouter(controllers);
        _libraryPictures = new CoverCache(Loggers.CreateLogger<CoverCache>(), System.IsCoverAddressAllowed, maxImages: 300);
        Library = new PlayerLibrary(_bridge, _libraryPictures);

        Playback = new PlaybackCoordinator(Listeners, Media, Output, Config, Clock, Loggers.CreateLogger<PlaybackCoordinator>());
        State = new StateHub(Media, MediaSessions, Audio, Listeners, Playback, Clock, Loggers.CreateLogger<StateHub>());
        State.Players = () => PlayerApps.Recent;
        RemoteView = new RemoteViewService(this, _power);
        Audio.Changed += State.Notify;
        State.IsRemoteViewActive = () => RemoteView.IsActive;
        State.ConnectionOf = Connections.For;
        State.IsRestartPending = () => _restartPending;
        RemoteView.ActiveChanged += State.Notify;

        Tailscale = new Tailscale(System.Commands, Config, Loggers.CreateLogger<Tailscale>(), System.FindTailscale);
        Extension = new PlayerExtensionInstaller(
            new ExtensionSetup(System.FindSpicetify, System.SpicetifyData, UpdaterSetup.GitHubApi, Earshot.Core.Update.ReleaseKeys.Trusted,
                () => _bridge?.HasLibrary ?? false),
            System.Commands,
            Loggers.CreateLogger<PlayerExtensionInstaller>());
        Extension.Changed += State.Notify;
        State.HasPlayerExtension = () => Extension.IsInstalledOrConnected;
        Setup = new SetupRunner(SetupSteps.Create(new SetupContext(Config, Paths, Ffmpeg, Tailscale, Output, System, () => PublicPort, options.Safe)));
        _public = new PublicServer(this, options.PublicPort ?? ports.Public);
        _admin = new AdminServer(this, options.AdminPort ?? ports.Admin);
        _refresh = new Timer(_ => _ = RefreshAsync());

        // Only the installed single exe replaces itself. A build from source is many files, and safe mode changes nothing.
        var isSingleFile = !File.Exists(Path.Combine(AppContext.BaseDirectory, typeof(HostApp).Assembly.GetName().Name + ".dll"));
        var exe = System.Program.Target;
        Updates = new Updater(
            new UpdaterSetup(
                exe,
                !options.Safe && isSingleFile && string.Equals(Environment.ProcessPath, exe, StringComparison.OrdinalIgnoreCase),
                typeof(HostApp).Assembly.GetName().Version ?? new Version(0, 0, 0),
                UpdaterSetup.GitHubApi,
                Earshot.Core.Update.ReleaseKeys.Trusted,
                UpdaterSetup.FileVersion,
                UpdaterSetup.Start),
            Config,
            () => Listeners.Count == 0 && !RemoteView.IsActive,
            Clock,
            Loggers.CreateLogger<Updater>());
    }

    public HostOptions Options { get; }
    public AppPaths Paths { get; }
    public SystemServices System { get; }
    public ILoggerFactory Loggers { get; }
    public TimeProvider Clock { get; }
    public ConfigStore Config { get; }
    public FfmpegLocator Ffmpeg { get; }
    public DeviceRegistry Devices { get; }
    public PairingService Pairing { get; }
    public ListenerTracker Listeners { get; }
    public CoverCache Covers { get; }
    public AudioHub Audio { get; }
    public OutputSwitchService Output { get; }
    public MediaRouter Media { get; }
    public PlayerLibrary Library { get; }
    public IMediaSessionList? MediaSessions { get; }
    public IPlayerApps PlayerApps { get; }
    public PlaybackCoordinator Playback { get; }
    public StateHub State { get; }
    public RemoteViewService RemoteView { get; }
    public Tailscale Tailscale { get; }
    public ConnectionWatch Connections { get; } = new();
    public SetupRunner Setup { get; }
    public PlayerExtensionInstaller Extension { get; }
    public Updater Updates { get; }

    public int PublicPort => _public.Port;
    public int AdminPort => _admin.Port;
    public int? BridgePort => _bridge?.ListeningPort;
    public string? BridgeError => _bridge?.Error;
    public bool BridgeHasPlayer => _bridge?.IsAvailable ?? false;
    public bool RestartPending => _restartPending;
    public string AdminToken => _admin.Token;

    /// <summary>Address that opens the settings panel already signed in, once: it carries a launch code, not the token.</summary>
    public string NewPanelUrl() => $"http://127.0.0.1:{AdminPort}/#{_admin.CreateLaunchCode()}";

    public async Task StartAsync()
    {
        Output.Restore(); // in case the previous run ended badly
        _power.Start();
        if (_bridge is not null)
        {
            await _bridge.StartAsync();
        }
        if (_systemMedia is not null)
        {
            await _systemMedia.StartAsync();
        }
        await _public.StartAsync();
        await _admin.StartAsync();
        _refresh.Change(TimeSpan.Zero, RefreshInterval);
        Updates.Start();
        Loggers.CreateLogger<HostApp>().LogInformation(
            "Earshot {Version} started. Public port {Public}, admin port {Admin}", typeof(HostApp).Assembly.GetName().Version, PublicPort, AdminPort);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        // Every piece is closed even if another one fails: the PC must never be left on the silent cable.
        await CloseAsync(_refresh.DisposeAsync);
        await CloseAsync(Updates.DisposeAsync);
        await CloseAsync(Extension.Dispose);
        await CloseAsync(RemoteView.Dispose);
        await CloseAsync(_public.DisposeAsync);
        await CloseAsync(_admin.DisposeAsync);
        await CloseAsync(Playback.DisposeAsync);
        await CloseAsync(Output.Restore);
        await CloseAsync(Audio.Dispose);
        if (_bridge is not null)
        {
            await CloseAsync(_bridge.DisposeAsync);
        }
        await CloseAsync(() => _systemMedia?.Dispose());
        await CloseAsync(State.Dispose);
        await CloseAsync(Covers.Dispose);
        await CloseAsync(_libraryPictures.Dispose);
        await CloseAsync(_power.Dispose);
        Loggers.Dispose();
        _log.Dispose();
    }

    private Task CloseAsync(Action close) => CloseAsync(() =>
    {
        close();
        return ValueTask.CompletedTask;
    });

    private async Task CloseAsync(Func<ValueTask> close)
    {
        try
        {
            await close();
        }
        catch (Exception e)
        {
            Loggers.CreateLogger<HostApp>().LogError(e, "Error while closing");
        }
    }

    /// <summary>Looks at what Windows and Tailscale do not tell by themselves.</summary>
    internal async Task RefreshAsync()
    {
        var isFirst = Interlocked.Increment(ref _refreshes) == 1;
        if (!isFirst && !State.HasClients && _refreshes % IdleRefreshes != 0)
        {
            return;
        }
        try
        {
            var restartPending = System.IsRestartPending();
            var changed = restartPending != _restartPending;
            _restartPending = restartPending;
            if (Connections.Update((await Tailscale.ReadStatusAsync()).Peers) || changed)
            {
                State.Notify();
            }
        }
        catch (Exception e)
        {
            // An exception in a timer would end the program.
            Loggers.CreateLogger<HostApp>().LogInformation("Status not available: {Message}", e.Message);
        }
    }
}
