using System.Threading.Channels;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Core.Playback;
using Earshot.Host.Audio;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Infrastructure;

/// <summary>Feeds <see cref="PresenceMachine"/> with what happens and carries out what it decides.</summary>
public sealed class PlaybackCoordinator : IAsyncDisposable
{
    /// <summary>A player that does not answer must not stop the rest.</summary>
    private static readonly TimeSpan OrderTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly PresenceMachine _machine;
    private readonly IMediaController _media;
    private readonly OutputSwitchService _output;
    private readonly ConfigStore _config;
    private readonly ILogger<PlaybackCoordinator> _logger;
    private readonly Channel<PresenceAction> _actions = Channel.CreateUnbounded<PresenceAction>();
    private readonly Task _worker;
    private readonly ITimer _timer;

    public PlaybackCoordinator(
        ListenerTracker listeners, IMediaController media, OutputSwitchService output, ConfigStore config, TimeProvider clock,
        ILogger<PlaybackCoordinator> logger)
    {
        _media = media;
        _output = output;
        _config = config;
        _logger = logger;
        _machine = new PresenceMachine(clock, ReadSettings());
        _worker = Task.Run(RunActionsAsync);
        // The count is read inside the lock, because two changes can be notified in the wrong order.
        listeners.CountChanged += _ => Do(() => _machine.OnListenersChanged(listeners.Count), "Listeners changed");
        media.Changed += OnMediaChanged;
        config.Changed += () => Do(() =>
        {
            _machine.Settings = ReadSettings();
            return _machine.Settings.SwitchOutput ? [] : _machine.Release();
        });
        OnMediaChanged();
        _timer = clock.CreateTimer(_ => Do(_machine.Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The phone shows why the music stopped.</summary>
    public bool PausedByEarshot
    {
        get
        {
            lock (_lock)
            {
                return _machine.PausedByEarshot;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _timer.DisposeAsync();
        Do(_machine.Release);
        _actions.Writer.TryComplete();
        await _worker;
    }

    private void OnMediaChanged() => Do(() =>
    {
        _machine.OnSourceState(_media.Current.State == PlaybackState.Playing);
        return [];
    });

    private void Do(Func<IReadOnlyList<PresenceAction>> step, string? log = null)
    {
        lock (_lock)
        {
            if (log is not null)
            {
                _logger.LogInformation("{Event}", log);
            }
            foreach (var action in step())
            {
                _actions.Writer.TryWrite(action);
            }
        }
    }

    /// <summary>One at a time and in order: the output has to change before the music resumes.</summary>
    private async Task RunActionsAsync()
    {
        await foreach (var action in _actions.Reader.ReadAllAsync())
        {
            _logger.LogInformation("{Action}", action);
            try
            {
                await RunAsync(action);
            }
            catch (Exception e)
            {
                // Whatever goes wrong with one action, the next ones still have to happen.
                _logger.LogError(e, "{Action} failed", action);
            }
        }
    }

    private async Task RunAsync(PresenceAction action)
    {
        switch (action)
        {
            case PresenceAction.SwitchOutput:
                _output.Switch();
                break;
            case PresenceAction.RestoreOutput:
                _output.Restore();
                break;
            case PresenceAction.PauseSource:
                await _media.ExecuteAsync(new MediaCommand(MediaCommandType.Pause)).WaitAsync(OrderTimeout);
                break;
            case PresenceAction.ResumeSource:
                await _media.ExecuteAsync(new MediaCommand(MediaCommandType.Play)).WaitAsync(OrderTimeout);
                break;
        }
    }

    private PresenceSettings ReadSettings() => _config.Read(c => new PresenceSettings(
        TimeSpan.FromSeconds(c.Playback.GraceSeconds), TimeSpan.FromHours(c.Playback.ResumeWindowHours), c.Playback.AutoPause, c.Audio.SwitchOutput));
}
