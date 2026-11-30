using Earshot.Core.Remote;
using Earshot.Host.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Remote;

/// <summary>One running H.264 encoder. Its first picture is always a key picture.</summary>
internal sealed class VideoEncoder : IDisposable
{
    /// <summary>Pictures waiting to be encoded. The gate keeps it below this.</summary>
    private const int InputQueue = FrameGate.MaxInFlight + 1;

    private readonly FlvReader _reader = new();
    private readonly FfmpegProcess _process;

    public VideoEncoder(string ffmpeg, VideoProfile profile, int width, int height, VideoQuality quality, Action<VideoFrame, string> onFrame, Action onExit, ILogger logger)
    {
        Width = width;
        Height = height;
        Quality = quality;
        _process = new FfmpegProcess(
            ffmpeg,
            profile.FfmpegArguments(width, height, quality),
            InputQueue,
            data =>
            {
                foreach (var frame in _reader.Push(data))
                {
                    onFrame(frame, _reader.Codec ?? "");
                }
            },
            onExit,
            logger);
    }

    public int Width { get; }
    public int Height { get; }
    public VideoQuality Quality { get; }

    public void Encode(byte[] pixels) => _process.Write(pixels);

    public void Dispose() => _process.Dispose();
}

/// <summary>
/// Finds the best encoder that really works on this PC: it has to give back a picture after receiving just one, because the
/// window may not change again for a long time.
/// </summary>
internal sealed class EncoderSelector(FfmpegLocator ffmpeg, ILogger logger)
{
    private const int ProbeWidth = 640;
    private const int ProbeHeight = 360;

    /// <summary>Hardware encoders can take a moment to wake up.</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);

    private readonly SemaphoreSlim _probing = new(1);

    public VideoProfile? Selected { get; private set; }

    public async Task<VideoProfile?> SelectAsync()
    {
        await _probing.WaitAsync();
        try
        {
            if (Selected is not null || ffmpeg.Find() is not { } path)
            {
                return Selected;
            }
            foreach (var profile in VideoProfile.Candidates)
            {
                if (await WorksAsync(path, profile))
                {
                    logger.LogInformation("Video encoder: {Codec}", profile.Codec);
                    return Selected = profile;
                }
                logger.LogInformation("Video encoder not usable here: {Codec}", profile.Codec);
            }
            return null;
        }
        finally
        {
            _probing.Release();
        }
    }

    private async Task<bool> WorksAsync(string path, VideoProfile profile)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var encoder = new VideoEncoder(
            path, profile, ProbeWidth, ProbeHeight, VideoQuality.Max,
            (frame, _) => result.TrySetResult(frame.IsKey),
            () => result.TrySetResult(false),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        encoder.Encode(new byte[ProbeWidth * ProbeHeight * 4]);
        var first = await Task.WhenAny(result.Task, Task.Delay(ProbeTimeout));
        return first == result.Task && await result.Task;
    }
}
