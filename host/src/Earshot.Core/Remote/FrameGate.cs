namespace Earshot.Core.Remote;

/// <summary>
/// Decides when to capture a picture. Nothing is sent while the window does not change, while the phone is in the background,
/// or while the phone has not received the last ones: on a slow network the frame rate drops by itself instead of
/// accumulating delay.
/// </summary>
public sealed class FrameGate(TimeProvider clock)
{
    /// <summary>
    /// Pictures on their way to the phone, or waiting for its decoder. Each one adds its time to the delay, so few; but enough to
    /// keep the pace while the answers come back.
    /// </summary>
    public const int MaxInFlight = 3;

    /// <summary>
    /// Copies of the last picture sent after the window stops changing. Some decoders do not show a picture until the next
    /// ones arrive, even when the stream says that pictures are never reordered. They also sharpen the image, and cost almost
    /// nothing.
    /// </summary>
    public const int SettleFrames = 3;

    /// <summary>Soon, because on those decoders the last change is not seen until the copies push it out.</summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(50);

    private readonly Lock _lock = new();
    private uint _sent;
    private uint _acknowledged;
    private int _settleLeft;
    private long _lastSent;
    private bool _paused;

    public bool Paused
    {
        get
        {
            lock (_lock)
            {
                return _paused;
            }
        }
        set
        {
            lock (_lock)
            {
                _paused = value;
            }
        }
    }

    /// <summary>True if a new picture can be sent now.</summary>
    public bool CanSend
    {
        get
        {
            lock (_lock)
            {
                return !_paused && _sent - _acknowledged < MaxInFlight;
            }
        }
    }

    /// <summary>True if it is time to send the last picture again.</summary>
    public bool ShouldSettle
    {
        get
        {
            lock (_lock)
            {
                return !_paused && _settleLeft > 0 && _sent - _acknowledged < MaxInFlight && clock.GetElapsedTime(_lastSent) >= SettleDelay;
            }
        }
    }

    /// <summary>Call it when a picture goes to the encoder. <paramref name="isNew"/> is false for the copies.</summary>
    public void OnSent(bool isNew)
    {
        lock (_lock)
        {
            _sent++;
            _lastSent = clock.GetTimestamp();
            _settleLeft = isNew ? SettleFrames : _settleLeft - 1;
        }
    }

    /// <summary>The phone has received this many pictures in total.</summary>
    public void OnAcknowledged(uint total)
    {
        lock (_lock)
        {
            if (total <= _sent && total > _acknowledged)
            {
                _acknowledged = total;
            }
        }
    }

    /// <summary>The encoder was restarted, so what it had inside will never arrive. Returns how many pictures were sent before.</summary>
    public void OnEncoderRestarted(uint delivered)
    {
        lock (_lock)
        {
            _sent = delivered;
            _acknowledged = Math.Min(_acknowledged, delivered);
            _settleLeft = SettleFrames;
        }
    }
}
