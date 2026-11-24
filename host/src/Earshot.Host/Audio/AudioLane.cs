using System.Threading.Channels;
using Earshot.Core.Audio;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Audio;

/// <summary>One quality: its encoder and the listeners that share it.</summary>
internal sealed class AudioLane(AudioProfile profile, TimeProvider clock, ILogger logger) : IDisposable
{
    /// <summary>An encoder that ends before this has failed, and is not started again at once.</summary>
    private static readonly TimeSpan HealthyLife = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>PCM blocks waiting for the encoder.</summary>
    private const int EncoderQueue = 200;

    private readonly int _backlogFragments = (int)Math.Ceiling(profile.BufferMilliseconds / (double)AudioProfile.FragmentMilliseconds);

    private readonly Lock _lock = new();
    private readonly List<AudioSubscription> _subscribers = [];
    private readonly Queue<byte[]> _backlog = new();

    private FfmpegProcess? _encoder;
    private Fmp4Splitter? _splitter;
    private int _encoderRate;
    private byte[]? _header;
    private long _lastUsed;
    private long _encoderStarted;
    private int _failures;

    public AudioSubscription Subscribe()
    {
        lock (_lock)
        {
            var subscription = new AudioSubscription(Unsubscribe);
            if (_header is not null)
            {
                subscription.Push(_header);
                foreach (var fragment in _backlog)
                {
                    subscription.Push(fragment);
                }
            }
            _subscribers.Add(subscription);
            return subscription;
        }
    }

    /// <summary>True if it has listeners, or had them a moment ago.</summary>
    public bool IsNeeded(TimeSpan linger)
    {
        lock (_lock)
        {
            return _subscribers.Count > 0 || (_encoder is not null && clock.GetElapsedTime(_lastUsed) < linger);
        }
    }

    /// <summary>Problem to show to the user, or null.</summary>
    public string? Error
    {
        get
        {
            lock (_lock)
            {
                return _failures >= 2 ? $"FFmpeg cannot encode the {profile.Name} quality" : null;
            }
        }
    }

    /// <summary>True if it needs an encoder for that sample rate, and it is not too soon after a failure.</summary>
    public bool ShouldStart(int sampleRate)
    {
        lock (_lock)
        {
            if (_encoder is not null && clock.GetElapsedTime(_encoderStarted) > HealthyLife)
            {
                _failures = 0;
            }
            if (_encoder is not null && _encoderRate == sampleRate)
            {
                return false;
            }
            var delay = _failures == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(0.5 * Math.Pow(2, Math.Min(_failures, 10)));
            return clock.GetElapsedTime(_encoderStarted) >= (delay < MaxRetryDelay ? delay : MaxRetryDelay);
        }
    }

    public void StartEncoder(string ffmpegPath, int sampleRate)
    {
        lock (_lock)
        {
            StopEncoder();
            _encoderStarted = clock.GetTimestamp();
            // The splitter also identifies the encoder, to ignore what arrives late from a previous one.
            var splitter = _splitter = new Fmp4Splitter();
            _encoder = new FfmpegProcess(
                ffmpegPath,
                profile.FfmpegArguments(sampleRate),
                EncoderQueue,
                data => OnEncoded(splitter, data),
                () => OnEncoderExit(splitter),
                logger);
            _encoderRate = sampleRate;
            // There is nothing to send yet to the first listener, so its buffer is filled with silence.
            _encoder.Write(new byte[sampleRate * 4L * profile.BufferMilliseconds / 1000 / 4 * 4]);
            logger.LogInformation("Encoder started: {Quality}, {Rate} Hz", profile.Name, sampleRate);
        }
    }

    public void StopIfIdle(TimeSpan linger)
    {
        lock (_lock)
        {
            if (_encoder is not null && !IsNeeded(linger))
            {
                StopEncoder();
                logger.LogInformation("Encoder stopped: {Quality}", profile.Name);
            }
        }
    }

    public void Write(byte[] pcm)
    {
        lock (_lock)
        {
            _encoder?.Write(pcm);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            StopEncoder();
            foreach (var subscriber in _subscribers.ToList())
            {
                subscriber.Complete();
            }
        }
    }

    private void OnEncoded(Fmp4Splitter splitter, ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            if (splitter != _splitter)
            {
                return;
            }
            var fragments = splitter.Push(data);
            if (_header is null && splitter.Header is not null)
            {
                _header = splitter.Header;
                SendToAll(_header);
            }
            foreach (var fragment in fragments)
            {
                SendToAll(fragment);
                _backlog.Enqueue(fragment);
                while (_backlog.Count > _backlogFragments)
                {
                    _backlog.Dequeue();
                }
            }
        }
    }

    private void OnEncoderExit(Fmp4Splitter splitter)
    {
        lock (_lock)
        {
            if (splitter == _splitter)
            {
                logger.LogWarning("Encoder ended unexpectedly: {Quality}", profile.Name);
                _failures = clock.GetElapsedTime(_encoderStarted) < HealthyLife ? _failures + 1 : 1;
                StopEncoder(); // AudioHub starts another one when it is time
            }
        }
    }

    private void SendToAll(byte[] data)
    {
        foreach (var subscriber in _subscribers)
        {
            subscriber.Push(data);
        }
    }

    private void StopEncoder()
    {
        _encoder?.Dispose();
        _encoder = null;
        _splitter = null;
        _header = null;
        _backlog.Clear();
    }

    private void Unsubscribe(AudioSubscription subscription)
    {
        lock (_lock)
        {
            _subscribers.Remove(subscription);
            _lastUsed = clock.GetTimestamp();
        }
    }
}

/// <summary>What one listener has pending to receive.</summary>
public sealed class AudioSubscription(Action<AudioSubscription> onDispose) : IDisposable
{
    /// <summary>
    /// About 8 seconds. If the connection is that far behind, the stream is closed: the phone connects again
    /// and starts from live.
    /// </summary>
    private const int MaxPending = 8000 / AudioProfile.FragmentMilliseconds;

    private readonly Channel<byte[]> _channel = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(MaxPending) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public ChannelReader<byte[]> Reader => _channel.Reader;

    public void Dispose() => onDispose(this);

    internal void Push(byte[] data)
    {
        if (!_channel.Writer.TryWrite(data))
        {
            Complete();
        }
    }

    internal void Complete() => _channel.Writer.TryComplete();
}
