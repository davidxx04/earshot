using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Microsoft.Extensions.Logging;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Earshot.Host.Media;

/// <summary>A controller that can have several sessions to choose from.</summary>
public interface IMediaSessionList
{
    IReadOnlyList<MediaSessionInfo> Sessions { get; }

    /// <param name="id">Session to pin, or null to follow the current one.</param>
    void SelectSession(string? id);
}

/// <summary>The media apps that have played on this PC, which the phone can open again when none is open.</summary>
public interface IPlayerApps
{
    IReadOnlyList<PlayerAppInfo> Recent { get; }

    /// <summary>False if the app is not one of them or could not be started.</summary>
    bool Open(string id);
}

/// <summary>
/// The media controls of Windows (SMTC): whatever any app publishes there. Follows the session Windows considers current,
/// or the one the user pinned, which is remembered by its app id.
/// </summary>
public sealed class SystemMediaController : IMediaController, IMediaSessionList, IPlayerApps, IDisposable
{
    private readonly ConfigStore _config;
    private readonly CoverCache _covers;
    private readonly ILogger<SystemMediaController> _logger;
    private readonly Lock _attaching = new();
    private readonly SemaphoreSlim _refreshing = new(1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private int _refreshPending;
    private readonly bool _rememberEarshot;

    /// <param name="rememberEarshot">Remember the helper apps of the tests too, for the tests themselves.</param>
    public SystemMediaController(ConfigStore config, CoverCache covers, ILogger<SystemMediaController> logger, bool rememberEarshot = false)
    {
        _rememberEarshot = rememberEarshot;
        _config = config;
        _covers = covers;
        _logger = logger;
        ForgetWhatCannotBeOffered();
    }

    public event Action? Changed;

    public bool IsAvailable => _session is not null;

    public MediaSnapshot Current { get; private set; } = MediaSnapshot.Empty;

    public IReadOnlyList<MediaSessionInfo> Sessions
    {
        get
        {
            var pinned = _config.Read(c => c.Playback.PinnedSession);
            return Try(() => _manager?.GetSessions()
                .Select(s => s.SourceAppUserModelId)
                .Distinct()
                .Select(id => new MediaSessionInfo(id, PlayerApps.FriendlyName(id), id == pinned))
                .ToList()) ?? [];
        }
    }

    public IReadOnlyList<PlayerAppInfo> Recent => _config.Read(c =>
        c.Playback.RecentPlayers.Where(p => IsOffered(p) && PlayerApps.Launch(p) is not null).Select(p => new PlayerAppInfo(p.Id, p.Name)).ToList());

    public bool Open(string id)
    {
        var app = _config.Read(c => c.Playback.RecentPlayers.FirstOrDefault(p => p.Id == id && IsOffered(p)));
        if (app is null || PlayerApps.Launch(app) is not var (file, arguments))
        {
            return false;
        }
        try
        {
            _logger.LogInformation("Opening {App} for the phone", app.Name);
            using var process = Process.Start(new ProcessStartInfo(file, arguments ?? "")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(file) ?? "",
            });
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning("Could not open {App}: {Message}", app.Name, e.Message);
            return false;
        }
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => SelectCurrent();
            _manager.CurrentSessionChanged += (_, _) => SelectCurrent();
            SelectCurrent();
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Windows media controls are not available: {Message}", e.Message);
        }
    }

    public void SelectSession(string? id)
    {
        _config.Update(c => c.Playback.PinnedSession = string.IsNullOrEmpty(id) ? null : id);
        SelectCurrent();
        Changed?.Invoke();
    }

    public async Task ExecuteAsync(MediaCommand command)
    {
        if (_session is not { } session)
        {
            return;
        }
        try
        {
            await ExecuteAsync(session, command);
        }
        catch (Exception e)
        {
            // The app may have just closed, and each one fails in its own way.
            _logger.LogInformation("The media app did not accept {Command}: {Message}", command.Type, e.Message);
        }
    }

    public void Dispose()
    {
        Detach();
        _manager = null;
    }

    private static async Task ExecuteAsync(GlobalSystemMediaTransportControlsSession session, MediaCommand command)
    {
        switch (command.Type)
        {
            case MediaCommandType.Play:
                await session.TryPlayAsync();
                break;
            case MediaCommandType.Pause:
                await session.TryPauseAsync();
                break;
            case MediaCommandType.TogglePlayPause:
                await session.TryTogglePlayPauseAsync();
                break;
            case MediaCommandType.Next:
                await session.TrySkipNextAsync();
                break;
            case MediaCommandType.Previous:
                await session.TrySkipPreviousAsync();
                break;
            case MediaCommandType.Seek:
                await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(command.Value ?? 0).Ticks);
                break;
            case MediaCommandType.ToggleShuffle:
                await session.TryChangeShuffleActiveAsync(!(session.GetPlaybackInfo().IsShuffleActive ?? false));
                break;
            case MediaCommandType.ToggleRepeat:
                var next = session.GetPlaybackInfo().AutoRepeatMode switch
                {
                    MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List,
                    MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
                    _ => MediaPlaybackAutoRepeatMode.None,
                };
                await session.TryChangeAutoRepeatModeAsync(next);
                break;
        }
    }

    /// <summary>Picks the pinned session if it exists, or else the current one.</summary>
    private void SelectCurrent()
    {
        var pinned = _config.Read(c => c.Playback.PinnedSession);
        var session = Try(() => _manager?.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == pinned) ?? _manager?.GetCurrentSession());
        // Always attached again: an app that restarts has a new session with the same id.
        lock (_attaching)
        {
            Detach();
            _session = Try(() =>
            {
                if (session is not null)
                {
                    session.MediaPropertiesChanged += OnSessionChanged;
                    session.PlaybackInfoChanged += OnSessionChanged;
                    session.TimelinePropertiesChanged += OnSessionChanged;
                }
                return session;
            });
        }
        RequestRefresh();
    }

    private void Detach()
    {
        if (_session is { } old)
        {
            Try<object>(() =>
            {
                old.MediaPropertiesChanged -= OnSessionChanged;
                old.PlaybackInfoChanged -= OnSessionChanged;
                old.TimelinePropertiesChanged -= OnSessionChanged;
                return null;
            });
        }
        _session = null;
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) => RequestRefresh();

    /// <summary>Events come in bursts. At most one refresh runs and one more waits.</summary>
    private void RequestRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPending, 1) == 1)
        {
            return;
        }
        Task.Run(async () =>
        {
            await _refreshing.WaitAsync();
            try
            {
                _refreshPending = 0;
                Current = _session is { } session ? await ReadAsync(session) : MediaSnapshot.Empty;
                if (Current.State == PlaybackState.Playing && _session is { } playing)
                {
                    Remember(playing.SourceAppUserModelId);
                }
            }
            catch (Exception e)
            {
                _logger.LogInformation("Could not read the media session: {Message}", e.Message);
            }
            finally
            {
                _refreshing.Release();
            }
            Changed?.Invoke();
        });
    }

    private async Task<MediaSnapshot> ReadAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var properties = await session.TryGetMediaPropertiesAsync();
        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var controls = playback.Controls;
        var duration = timeline.EndTime - timeline.StartTime;
        var hasTimeline = duration > TimeSpan.Zero;
        return new MediaSnapshot
        {
            Source = "system",
            AppName = PlayerApps.FriendlyName(session.SourceAppUserModelId),
            Title = NullIfEmpty(properties?.Title),
            Artist = NullIfEmpty(properties?.Artist) ?? NullIfEmpty(properties?.AlbumArtist),
            Album = NullIfEmpty(properties?.AlbumTitle),
            CoverKey = await ReadCoverAsync(properties?.Thumbnail),
            State = playback.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackState.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackState.Paused,
                _ => PlaybackState.Stopped,
            },
            PositionSeconds = hasTimeline ? (timeline.Position - timeline.StartTime).TotalSeconds : null,
            // Some apps never fill in the time of the last update.
            PositionAt = timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : DateTimeOffset.UtcNow,
            DurationSeconds = hasTimeline ? duration.TotalSeconds : null,
            Shuffle = controls.IsShuffleEnabled ? playback.IsShuffleActive : null,
            Repeat = controls.IsRepeatEnabled ? ToRepeat(playback.AutoRepeatMode) : null,
            Can = new MediaCapabilities
            {
                PlayPause = controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled,
                Next = controls.IsNextEnabled,
                Previous = controls.IsPreviousEnabled,
                Seek = hasTimeline && controls.IsPlaybackPositionEnabled,
                Shuffle = controls.IsShuffleEnabled,
                Repeat = controls.IsRepeatEnabled,
            },
        };
    }

    /// <summary>Null if there is no cover or it cannot be read, which must not spoil the rest of the information.</summary>
    private async Task<string?> ReadCoverAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
        {
            return null;
        }
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size is 0 or > CoverPolicy.MaxBytes)
            {
                return null;
            }
            var data = new byte[stream.Size];
            await stream.AsStreamForRead().ReadExactlyAsync(data);
            return CoverPolicy.DetectContentType(data) is { } type ? _covers.Put(new CoverImage(data, type)) : null;
        }
        catch (Exception e)
        {
            _logger.LogInformation("Could not read the cover: {Message}", e.Message);
            return null;
        }
    }

    private bool IsOffered(PlayerApp app) => _rememberEarshot || !PlayerApps.IsEarshot(app.Id);

    private static RepeatMode? ToRepeat(MediaPlaybackAutoRepeatMode? mode) => mode switch
    {
        MediaPlaybackAutoRepeatMode.Track => RepeatMode.One,
        MediaPlaybackAutoRepeatMode.List => RepeatMode.All,
        MediaPlaybackAutoRepeatMode.None => RepeatMode.None,
        _ => null,
    };

    /// <summary>
    /// Earlier versions kept every app that played, even twice: they are cleaned once at the start, so that the state the phone
    /// reads often never has to look at files.
    /// </summary>
    private void ForgetWhatCannotBeOffered()
    {
        var kept = _config.Read(c => PlayerApps.Unique(c.Playback.RecentPlayers.Where(p => p.Path is null || AppProcess.CanOffer(p.Path))));
        if (kept.Count != _config.Read(c => c.Playback.RecentPlayers.Count))
        {
            _config.Update(c => c.Playback.RecentPlayers = kept);
        }
    }

    /// <summary>Puts the app that plays first among the recent ones. Only when it changes, which is rare.</summary>
    private void Remember(string id, bool again = true)
    {
        var last = _config.Read(c => c.Playback.RecentPlayers.FirstOrDefault());
        if (string.IsNullOrEmpty(id) || (PlayerApps.IsEarshot(id) && !_rememberEarshot) || (last?.Id == id && PlayerApps.Launch(last) is not null))
        {
            return;
        }
        // Store apps are opened by their id. The rest by their exe, which the id does not always tell.
        var path = PlayerApps.IsPackaged(id) ? null : (PlayerApps.IsExeName(id) ? AppProcess.ByName(id) : null) ?? AppProcess.Playing();
        if (path is not null && !AppProcess.CanOffer(path))
        {
            return;
        }
        var app = new PlayerApp(id, path is null ? PlayerApps.FriendlyName(id) : AppProcess.NameOf(path), path);
        if (PlayerApps.Launch(app) is not null)
        {
            _config.Update(c => c.Playback.RecentPlayers = PlayerApps.Add(c.Playback.RecentPlayers.Where(IsOffered), app));
        }
        else if (again)
        {
            // The sound may come a moment after the app says it plays.
            _ = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ =>
            {
                if (Current.State == PlaybackState.Playing && Try(() => _session?.SourceAppUserModelId) == id)
                {
                    Remember(id, again: false);
                }
            }, TaskScheduler.Default);
        }
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>The session can disappear between any two calls.</summary>
    private static T? Try<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or InvalidCastException)
        {
            return null;
        }
    }
}
