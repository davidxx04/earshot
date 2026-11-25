using Earshot.Core.Audio;
using Earshot.Core.Config;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Tests.Host;

/// <summary>What happens when the audio device or FFmpeg fail. Here FFmpeg is a program that ends at once.</summary>
public sealed class AudioHubTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-audio-").FullName;
    private readonly string? _previous = Environment.GetEnvironmentVariable("EARSHOT_FFMPEG");
    private readonly FailingSources _sources = new();
    private readonly AudioHub _hub;

    public AudioHubTests()
    {
        Environment.SetEnvironmentVariable("EARSHOT_FFMPEG", Path.Combine(Environment.SystemDirectory, "hostname.exe"));
        var config = new ConfigStore(Path.Combine(_folder, "config.json"));
        _hub = new AudioHub(_sources, new FfmpegLocator(config, new AppPaths(null)), TimeProvider.System, NullLogger<AudioHub>.Instance);
    }

    public void Dispose()
    {
        _hub.Dispose();
        Environment.SetEnvironmentVariable("EARSHOT_FFMPEG", _previous);
        Directory.Delete(_folder, recursive: true);
    }

    public static TheoryData<Exception> Failures => new()
    {
        new UnauthorizedAccessException("The microphone is blocked by the privacy settings"),
        new ArgumentException("The format is not supported"),
        new FileNotFoundException("The device is gone"),
        new System.Runtime.InteropServices.COMException("The device is in use"),
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Any_error_of_the_device_is_shown_and_retried(Exception failure)
    {
        _sources.Failure = failure;
        using var subscription = _hub.Subscribe(AudioQuality.High);
        Assert.Equal(failure.Message, _hub.Error);

        _sources.Failure = null;
        await TestHost.EventuallyAsync(() => _sources.Started > 0, "started again");
        await TestHost.EventuallyAsync(() => _hub.Error != failure.Message, "error cleared");
    }

    [Fact]
    public async Task A_device_that_fails_to_start_is_released()
    {
        _sources.FailOnStart = true;
        using var subscription = _hub.Subscribe(AudioQuality.High);
        await TestHost.EventuallyAsync(() => _sources.Disposed >= 2, "released");
        Assert.True(_sources.Created - _sources.Disposed <= 1);
        Assert.InRange(_sources.Created, 2, 6); // about one per second
    }

    [Fact]
    public async Task When_the_device_changes_it_is_opened_again()
    {
        using var subscription = _hub.Subscribe(AudioQuality.High);
        Assert.Equal(1, _sources.Started);
        _sources.Last!.RaiseStopped();
        await TestHost.EventuallyAsync(() => _sources.Started == 2, "opened again");
        Assert.Equal(1, _sources.Disposed);
    }

    [Fact]
    public async Task An_ffmpeg_that_ends_at_once_is_not_started_all_the_time()
    {
        using var subscription = _hub.Subscribe(AudioQuality.High);
        await TestHost.EventuallyAsync(() => _hub.Error?.Contains("FFmpeg") == true, "error shown");
        Assert.Contains("high", _hub.Error);
    }

    [Fact]
    public async Task Everything_stops_when_nobody_listens()
    {
        var subscription = _hub.Subscribe(AudioQuality.Max);
        subscription.Dispose();
        await TestHost.EventuallyAsync(() => _sources.Disposed == 1, "closed", TimeSpan.FromSeconds(20));
    }

    private sealed class FailingSources : IAudioSourceFactory
    {
        private int _disposed;

        public Exception? Failure { get; set; }
        public bool FailOnStart { get; set; }
        public int Created { get; private set; }
        public int Started { get; private set; }
        public int Disposed => _disposed;
        public Source? Last { get; private set; }

        public IAudioSource Create()
        {
            if (Failure is not null)
            {
                throw Failure;
            }
            Created++;
            return Last = new Source(this);
        }

        public sealed class Source(FailingSources owner) : IAudioSource
        {
            public int SampleRate => 48000;
            public string Description => "Test";
            public bool IsLoopback => false;

            public event Action<byte[]>? Data
            {
                add { }
                remove { }
            }

            public event Action? Stopped;

            public void Start()
            {
                if (owner.FailOnStart)
                {
                    throw new InvalidOperationException("Not now");
                }
                owner.Started++;
            }

            public void RaiseStopped() => Stopped?.Invoke();

            public void Dispose() => Interlocked.Increment(ref owner._disposed);
        }
    }
}
