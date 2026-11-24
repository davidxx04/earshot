namespace Earshot.Core.Audio;

/// <summary>
/// Windows delivers no audio at all while nothing is playing, and a stream with no data makes the phone stall.
/// This decides how much silence to add so that the stream always advances in real time.
/// </summary>
public sealed class SilenceFiller(TimeProvider clock, int sampleRate)
{
    private const int BytesPerSample = 4; // 16-bit stereo

    /// <summary>Normal gaps between capture callbacks are shorter than this.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Longest gap that is filled. After the PC has been asleep, the clock says that hours have passed, and nobody wants them.
    /// </summary>
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(1);

    private long _coveredUntil = clock.GetTimestamp();

    /// <summary>Call it when real audio arrives.</summary>
    public void OnAudio() => _coveredUntil = clock.GetTimestamp();

    /// <summary>Call it regularly. Returns how many bytes of silence to write now (0 most of the time).</summary>
    public int BytesOfSilenceNeeded()
    {
        var gap = clock.GetElapsedTime(_coveredUntil);
        if (gap < Tolerance)
        {
            return 0;
        }
        if (gap > MaxGap)
        {
            _coveredUntil = clock.GetTimestamp() - (long)(MaxGap.TotalSeconds * clock.TimestampFrequency);
            gap = MaxGap;
        }
        // Leave a margin of one tolerance uncovered, so real audio that is about to arrive does not add up with it.
        var fill = gap - Tolerance / 2;
        var samples = (long)(fill.TotalSeconds * sampleRate);
        _coveredUntil += (long)(samples / (double)sampleRate * clock.TimestampFrequency);
        return (int)(samples * BytesPerSample);
    }
}
