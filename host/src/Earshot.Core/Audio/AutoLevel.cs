using System.Buffers.Binary;

namespace Earshot.Core.Audio;

/// <summary>
/// Raises quiet audio. The phone gets the level that the player sends, so a player at half volume sounds quiet on the phone even
/// at its loudest, while on the PC the speakers made up for it.
/// <para>
/// The gain follows the loudest recent peaks: it goes down at once when a sample would pass the ceiling, and up slowly after a few
/// seconds without that, so the music keeps its own ups and downs. It never goes below 1: audio that already reaches the top
/// passes as it is.
/// </para>
/// </summary>
public sealed class AutoLevel(int sampleRate)
{
    /// <summary>+18 dB. Enough for a player at a quarter of its volume.</summary>
    public const double MaxGain = 8;

    /// <summary>The loudest a sample may become: just below the top, which is 32767.</summary>
    public const int Ceiling = 31800;

    /// <summary>1 dB below the ceiling: peaks this loud mean that the gain is right.</summary>
    private const double Near = Ceiling * 0.89;

    /// <summary>Seconds without coming near the ceiling before the gain goes up.</summary>
    private const double HoldSeconds = 4;

    private const double RiseDecibelsPerSecond = 1.5;

    public int SampleRate => sampleRate;

    private readonly long _hold = (long)(sampleRate * HoldSeconds);
    private readonly double _rise = Math.Pow(10, RiseDecibelsPerSecond / 20 / sampleRate);
    private long _quietFrames;

    /// <summary>Starts high: the first loud sample brings it down at once, so nothing has to wait for it to rise.</summary>
    public double Gain { get; private set; } = MaxGain;

    /// <summary>Applies the gain in place to 16-bit little-endian stereo.</summary>
    public void Apply(Span<byte> pcm)
    {
        for (var i = 0; i + 4 <= pcm.Length; i += 4)
        {
            var left = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            var right = BinaryPrimitives.ReadInt16LittleEndian(pcm[(i + 2)..]);
            var peak = Math.Max(Math.Abs((int)left), Math.Abs((int)right));
            var reached = peak * Gain;
            if (reached > Ceiling)
            {
                Gain = Math.Max(1, (double)Ceiling / peak);
                _quietFrames = 0;
            }
            else if (reached >= Near)
            {
                _quietFrames = 0; // the gain is right: going up would only cut the next peak
            }
            else if (_quietFrames < _hold)
            {
                _quietFrames++;
            }
            else if (Gain < MaxGain)
            {
                Gain = Math.Min(MaxGain, Gain * _rise);
            }
            if (Gain > 1)
            {
                BinaryPrimitives.WriteInt16LittleEndian(pcm[i..], Scale(left));
                BinaryPrimitives.WriteInt16LittleEndian(pcm[(i + 2)..], Scale(right));
            }
        }
    }

    private short Scale(short sample) => (short)Math.Clamp(Math.Round(sample * Gain), short.MinValue, short.MaxValue);
}
