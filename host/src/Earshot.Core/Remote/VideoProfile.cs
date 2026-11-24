namespace Earshot.Core.Remote;

/// <summary>One H.264 encoder of FFmpeg, set up for low latency: no B-frames, no lookahead, one picture out for each picture in.</summary>
public sealed record VideoProfile(string Codec, string PixelFormat, Func<int, IReadOnlyList<string>> Options)
{
    public const int MaxFramesPerSecond = 30;
    public const int MaxWidth = 2560;

    private const int WifiKbps = 8000;
    private const int MeteredKbps = 2500;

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

    public static int BitrateFor(bool metered) => metered ? MeteredKbps : WifiKbps;

    /// <summary>Size of the encoded picture: even numbers, as H.264 needs, and no wider than the limit.</summary>
    public static (int Width, int Height) OutputSize(int width, int height)
    {
        if (width > MaxWidth)
        {
            height = (int)Math.Round(height * (double)MaxWidth / width);
            width = MaxWidth;
        }
        return (Math.Max(2, width & ~1), Math.Max(2, height & ~1));
    }

    /// <summary>FFmpeg arguments: BGRA pictures on stdin, FLV on stdout (see <see cref="FlvReader"/>).</summary>
    public IReadOnlyList<string> FfmpegArguments(int width, int height, int kbps)
    {
        var (outWidth, outHeight) = OutputSize(width, height);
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
