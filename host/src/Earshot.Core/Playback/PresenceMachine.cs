namespace Earshot.Core.Playback;

public enum PresenceAction
{
    SwitchOutput,
    RestoreOutput,
    PauseSource,
    ResumeSource,
}

/// <summary>
/// Decides what to do when listeners come and go: switch the audio output, pause the source app when the last listener
/// is lost, and resume it when somebody comes back. Pure logic: it returns the actions, in order, and somebody else runs them.
/// </summary>
public sealed class PresenceMachine(TimeProvider clock, PresenceSettings settings)
{
    private int _listeners;
    private DateTimeOffset? _lostAt;
    private DateTimeOffset _pausedAt;
    private bool _sourcePlaying;
    private bool _pauseConfirmed;

    /// <summary>The source was paused because the connection was lost, and nobody has started it again.</summary>
    public bool PausedByEarshot { get; private set; }

    /// <summary>The default output is currently the virtual cable because of us.</summary>
    public bool OutputSwitched { get; private set; }

    public PresenceSettings Settings { get; set; } = settings;

    public IReadOnlyList<PresenceAction> OnListenersChanged(int count)
    {
        var hadListeners = _listeners > 0;
        _listeners = count;
        if (count == 0)
        {
            if (hadListeners)
            {
                _lostAt = clock.GetUtcNow();
            }
            return [];
        }

        _lostAt = null;
        var actions = new List<PresenceAction>();
        if (!OutputSwitched && Settings.SwitchOutput)
        {
            OutputSwitched = true;
            actions.Add(PresenceAction.SwitchOutput);
        }
        // The output goes first, so the music does not come out of the speakers when it resumes.
        if (!hadListeners && PausedByEarshot && clock.GetUtcNow() - _pausedAt <= Settings.ResumeWindow)
        {
            PausedByEarshot = false;
            actions.Add(PresenceAction.ResumeSource);
        }
        return actions;
    }

    /// <summary>Call it whenever the state of the source app is known.</summary>
    public void OnSourceState(bool playing)
    {
        if (PausedByEarshot)
        {
            // The report that arrives right after our pause may still say "playing", so only a
            // paused -> playing change means that somebody pressed play.
            if (!playing)
            {
                _pauseConfirmed = true;
            }
            else if (_pauseConfirmed)
            {
                PausedByEarshot = false;
            }
        }
        _sourcePlaying = playing;
    }

    /// <summary>Call it about once per second.</summary>
    public IReadOnlyList<PresenceAction> Tick()
    {
        if (_lostAt is not { } lostAt || clock.GetUtcNow() - lostAt < Settings.Grace)
        {
            return [];
        }
        _lostAt = null;

        var actions = new List<PresenceAction>();
        if (_sourcePlaying && Settings.AutoPause)
        {
            PausedByEarshot = true;
            _pauseConfirmed = false;
            _pausedAt = clock.GetUtcNow();
            actions.Add(PresenceAction.PauseSource);
        }
        actions.AddRange(Release());
        return actions;
    }

    /// <summary>Puts the output back. Also used when the program closes.</summary>
    public IReadOnlyList<PresenceAction> Release()
    {
        if (!OutputSwitched)
        {
            return [];
        }
        OutputSwitched = false;
        return [PresenceAction.RestoreOutput];
    }
}

public sealed record PresenceSettings(TimeSpan Grace, TimeSpan ResumeWindow, bool AutoPause, bool SwitchOutput);
