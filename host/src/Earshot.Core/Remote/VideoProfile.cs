namespace Earshot.Core.Remote;

/// <summary>What the phone asks for. Auto, on the phone, is High on wifi and Saver on mobile data or through a relay.</summary>
public enum VideoQuality
{
    /// <summary>Full resolution, for good wifi and zooming in.</summary>
    Max,

    /// <summary>Enough for the screen of a phone, with room to zoom.</summary>
    High,

    /// <summary>Small and light, for mobile data.</summary>
    Saver,
}

/// <summary>One H.264 encoder of FFmpeg, set up for low latency: no B-frames, no lookahead, one picture out for each picture in.</summary>
public sealed record VideoProfile(string Codec, string PixelFormat, Func<int, IReadOnlyList<string>> Options)
{
    public const int MaxFramesPerSecond = 30;

    /// <summary>Order of preference: NVIDIA, Intel, whatever Windows offers, and software, which works everywhere.</summary>
    public static IReadOnlyList<VideoProfile> Candidates { get; } =
    [
        new("h264_nvenc", "nv12", kbps =>
        [
            "-preset", "p4", "-tune", "ull", "-zerolatency", "1", "-delay", "0", "-rc", "vbr", "-cq", "23", "-b:v", "0",
            "-maxrate", $"{kbps}k", "-bufsize", $"{kbps / 2}k", "-profile:v", "main", "-refs", "1",
        ]),
        new("h264_qsv", "nv12", kbps =>
        [
            "-preset", "faster", "-async_depth", "1", "-look_ahead", "0", "-global_quality", "23", "-maxrate", $"{kbps}k", "-profile:v", "main",
        ]),
        new("h264_mf", "nv12", kbps =>
        [
            "-rate_control", "ld_vbr", "-scenario", "display_remoting", "-b:v", $"{kbps}k",
        ]),
        new("libx264", "yuv420p", kbps =>
        [
            "-preset", "veryfast", "-tune", "zerolatency", "-crf", "23", "-maxrate", $"{kbps}k", "-bufsize", $"{kbps / 2}k", "-profile:v", "main",
        ]),
    ];

    /// <summary>
    /// Widest picture and most kbps of each quality. Smaller pictures arrive sooner and are decoded sooner: a phone of 720 pixels
    /// shows a window of 2560 at less than half its size anyway.
    /// </summary>
    public static (int MaxWidth, int Kbps) LimitsOf(VideoQuality quality) => quality switch
    {
        VideoQuality.Max => (2560, 8000),
        VideoQuality.High => (1600, 4000),
        _ => (1280, 1500),
    };

    public static VideoQuality? ParseQuality(string? name) => name switch
    {
        "max" => VideoQuality.Max,
        "high" => VideoQuality.High,
        "saver" => VideoQuality.Saver,
        _ => null,
    };

    /// <summary>Size of the encoded picture: even numbers, as H.264 needs, and no wider than the limit of the quality.</summary>
    public static (int Width, int Height) OutputSize(int width, int height, VideoQuality quality)
    {
        var maxWidth = LimitsOf(quality).MaxWidth;
        if (width > maxWidth)
        {
            height = (int)Math.Round(height * (double)maxWidth / width);
            width = maxWidth;
        }
        return (Math.Max(2, width & ~1), Math.Max(2, height & ~1));
    }

    /// <summary>FFmpeg arguments: BGRA pictures on stdin, FLV on stdout (see <see cref="FlvReader"/>).</summary>
    public IReadOnlyList<string> FfmpegArguments(int width, int height, VideoQuality quality)
    {
        var (outWidth, outHeight) = OutputSize(width, height, quality);
        var kbps = LimitsOf(quality).Kbps;
        return
        [
            "-hide_banner", "-loglevel", "error", "-nostats",
            "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", $"{width}x{height}", "-framerate", MaxFramesPerSecond.ToString(),
            "-use_wallclock_as_timestamps", "1", "-i", "pipe:0",
            "-vf", $"scale={outWidth}:{outHeight}:out_color_matrix=bt709:out_range=tv,format={PixelFormat}",
            "-fps_mode", "passthrough",
            "-c:v", Codec, .. Options(kbps),
            // Key pictures come from restarting the encoder, so it never makes one by itself.
            "-bf", "0", "-g", "100000",
            "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
            "-flush_packets", "1", "-f", "flv", "-flvflags", "no_duration_filesize", "pipe:1",
        ];
    }
}
