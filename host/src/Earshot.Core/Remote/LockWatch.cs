namespace Earshot.Core.Remote;

/// <summary>
/// Notices when Windows is locked and unlocked. While it is locked no window can be seen or used, so the phone has to know why.
/// Asking is cheap but not free, and the video loop asks many times per second, so the answer is kept for a moment.
/// </summary>
public sealed class LockWatch(Func<bool> isLocked, TimeProvider clock)
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private long? _asked;

    public bool IsLocked { get; private set; }

    /// <summary>True if it has just been locked or unlocked.</summary>
    public bool Changed()
    {
        if (_asked is { } asked && clock.GetElapsedTime(asked) < Interval)
        {
            return false;
        }
        _asked = clock.GetTimestamp();
        var before = IsLocked;
        IsLocked = isLocked();
        return IsLocked != before;
    }
}
