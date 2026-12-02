using Earshot.Core.Audio;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Audio;

/// <summary>
/// Connects the audio source with the listeners. There is one encoder per quality in use, shared by every listener of that
/// quality. Everything starts with the first listener and stops a little after the last one leaves.
/// </summary>
public sealed class AudioHub : IDisposable
{
    private const int TickMilliseconds = 50;

    /// <summary>How long an encoder stays alive without listeners, so a reconnection is immediate.</summary>
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly IAudioSourceFactory _sources;
    private readonly FfmpegLocator _ffmpeg;
    private readonly TimeProvider _clock;
    private readonly ILogger<AudioHub> _logger;
    private readonly Func<bool> _autoLevel;
    private readonly Dictionary<AudioQuality, AudioLane> _lanes;
    private readonly Timer _timer;

    private IAudioSource? _source;
    private SilenceFiller? _silence;
    private AutoLevel? _level;
    private long _lastFailure;
    private bool _disposed;

    /// <param name="autoLevel">Whether quiet audio is raised (<see cref="AutoLevel"/>). Asked for every piece of audio.</param>
    public AudioHub(IAudioSourceFactory sources, FfmpegLocator ffmpeg, TimeProvider clock, ILogger<AudioHub> logger, Func<bool>? autoLevel = null)
    {
        _sources = sources;
        _ffmpeg = ffmpeg;
        _clock = clock;
        _logger = logger;
        _autoLevel = autoLevel ?? (() => false);
        _lanes = AudioProfile.All.ToDictionary(p => p.Quality, p => new AudioLane(p, clock, logger));
        _timer = new Timer(_ => Tick(), null, TickMilliseconds, TickMilliseconds);
    }

    /// <summary>Raised when something that the phones show changes.</summary>
    public event Action? Changed;

    /// <summary>Problem to show to the user, or null.</summary>
    public string? Error { get; private set; }

    public string? SourceDescription { get; private set; }

    public bool IsLoopback { get; private set; }

    /// <summary>Stops every stream without closing the connections. Used by "Pause streaming".</summary>
    public bool Paused { get; set; }

    public AudioSubscription Subscribe(AudioQuality quality)
    {
        lock (_lock)
        {
            var subscription = _lanes[quality].Subscribe();
            EnsureRunning();
            return subscription;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _timer.Dispose();
            StopSource();
            foreach (var lane in _lanes.Values)
            {
                lane.Dispose();
            }
        }
    }

    /// <summary>Opens the source and the encoders that somebody needs. Called under the lock.</summary>
    private void EnsureRunning()
    {
        var active = _lanes.Values.Where(l => l.IsNeeded(Linger)).ToList();
        if (active.Count == 0)
        {
            StopSource();
            return;
        }
        if (_lastFailure != 0 && _clock.GetElapsedTime(_lastFailure) < RetryDelay)
        {
            return;
        }
        try
        {
            var source = _source ?? StartSource();
            foreach (var lane in active.Where(l => l.ShouldStart(source.SampleRate)))
            {
                var ffmpeg = _ffmpeg.Find() ?? throw new InvalidOperationException("FFmpeg is not installed");
                lane.StartEncoder(ffmpeg, source.SampleRate);
            }
            _lastFailure = 0;
            SetError(active.Select(l => l.Error).FirstOrDefault(e => e is not null));
        }
        catch (Exception e)
        {
            // Drivers fail in many ways, and this also runs in a timer, where an exception would end the program.
            SetError(e.Message);
            _lastFailure = _clock.GetTimestamp();
            StopSource();
        }
    }

    private void SetError(string? error)
    {
        if (Error == error)
        {
            return;
        }
        Error = error;
        if (error is not null)
        {
            _logger.LogError("Audio cannot start: {Message}", error);
        }
        Changed?.Invoke();
    }

    private IAudioSource StartSource()
    {
        var source = _sources.Create();
        source.Data += pcm => OnAudio(source, pcm);
        source.Stopped += () => OnSourceStopped(source);
        try
        {
            source.Start();
        }
        catch
        {
            Task.Run(source.Dispose);
            throw;
        }
        _source = source;
        _silence = new SilenceFiller(_clock, source.SampleRate);
        if (_level is null || _level.SampleRate != source.SampleRate)
        {
            _level = new AutoLevel(source.SampleRate);
        }
        SourceDescription = source.Description;
        IsLoopback = source.IsLoopback;
        Changed?.Invoke();
        _logger.LogInformation("Audio source: {Description}, {Rate} Hz", source.Description, source.SampleRate);
        return source;
    }

    private void StopSource()
    {
        if (_source is { } source)
        {
            // Disposing waits for the capture thread, which may be waiting for our lock, so it happens outside of it.
            Task.Run(source.Dispose);
        }
        _source = null;
        _silence = null;
    }

    private void OnAudio(IAudioSource source, byte[] pcm)
    {
        lock (_lock)
        {
            if (source == _source)
            {
                _silence!.OnAudio();
                if (Paused)
                {
                    pcm = new byte[pcm.Length];
                }
                else if (_autoLevel())
                {
                    _level!.Apply(pcm);
                }
                Distribute(pcm);
            }
        }
    }

    private void OnSourceStopped(IAudioSource source)
    {
        lock (_lock)
        {
            if (source == _source)
            {
                _logger.LogInformation("Audio source changed, opening it again");
                StopSource(); // the next tick opens a new one
            }
        }
    }

    private void Tick()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            EnsureRunning();
            foreach (var lane in _lanes.Values)
            {
                lane.StopIfIdle(Linger);
            }
            if (_silence?.BytesOfSilenceNeeded() is > 0 and var bytes)
            {
                Distribute(new byte[bytes]);
            }
        }
    }

    private void Distribute(byte[] pcm)
    {
        foreach (var lane in _lanes.Values)
        {
            lane.Write(pcm);
        }
    }
}
