namespace Earshot.Core.Audio;

public enum AudioQuality
{
    /// <summary>FLAC, lossless.</summary>
    Max,

    /// <summary>Opus at 192 kbps.</summary>
    High,

    /// <summary>Opus at 96 kbps.</summary>
    Saver,
}

/// <summary>How each quality is encoded and delivered.</summary>
/// <param name="BufferMilliseconds">
/// Audio that a listener receives at once when it connects, so its buffer starts full: the target plus one fragment.
/// </param>
public sealed record AudioProfile(AudioQuality Quality, string Name, string MimeType, int EstimatedMegabytesPerHour, int BufferMilliseconds)
{
    /// <summary>
    /// Length of each fMP4 fragment. The phone hears nothing of a fragment until it is complete, so it adds to the delay. Shorter
    /// ones waste data in headers: at 0.2 s, about 4 kbps.
    /// </summary>
    public const int FragmentMilliseconds = 200;

    public static readonly AudioProfile Max = new(AudioQuality.Max, "max", "audio/mp4; codecs=\"flac\"", 380, 1700);
    public static readonly AudioProfile High = new(AudioQuality.High, "high", "audio/mp4; codecs=\"opus\"", 85, 1200);
    public static readonly AudioProfile Saver = new(AudioQuality.Saver, "saver", "audio/mp4; codecs=\"opus\"", 45, 1200);

    public static IReadOnlyList<AudioProfile> All { get; } = [Max, High, Saver];

    public static AudioProfile? ByName(string? name) => All.FirstOrDefault(p => p.Name == name);

    /// <summary>FFmpeg arguments: 16-bit stereo PCM on stdin, fragmented MP4 on stdout.</summary>
    public IReadOnlyList<string> FfmpegArguments(int sampleRate)
    {
        string[] codec = Quality switch
        {
            AudioQuality.Max => ["-c:a", "flac", "-sample_fmt", "s16", "-strict", "-2"],
            AudioQuality.High => ["-c:a", "libopus", "-b:a", "192k", "-vbr", "on", "-application", "audio"],
            _ => ["-c:a", "libopus", "-b:a", "96k", "-vbr", "on", "-application", "audio"],
        };
        return
        [
            "-hide_banner", "-loglevel", "error", "-nostats",
            "-f", "s16le", "-ar", sampleRate.ToString(), "-ac", "2", "-probesize", "32", "-i", "pipe:0",
            .. codec,
            "-f", "mp4", "-movflags", "+empty_moov+default_base_moof+frag_keyframe",
            "-frag_duration", (FragmentMilliseconds * 1000).ToString(), "-flush_packets", "1", "pipe:1",
        ];
    }
}
