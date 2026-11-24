using System.Buffers.Binary;

namespace Earshot.Core.Audio;

/// <summary>Converts what Windows captures into what the encoders take: 16-bit little-endian stereo.</summary>
public static class PcmConverter
{
    public enum SampleFormat
    {
        Float32,
        Int16,
        Int24,
        Int32,
    }

    public static int BytesPerSample(SampleFormat format) => format switch
    {
        SampleFormat.Int16 => 2,
        SampleFormat.Int24 => 3,
        _ => 4,
    };

    /// <summary>Mono is duplicated. With more than two channels, the first two (front left and right) are kept.</summary>
    public static byte[] ToStereo16(ReadOnlySpan<byte> source, SampleFormat format, int channels)
    {
        var sampleSize = BytesPerSample(format);
        var frameSize = sampleSize * channels;
        var frames = source.Length / frameSize;
        var result = new byte[frames * 4];
        for (var frame = 0; frame < frames; frame++)
        {
            var left = ReadSample(source[(frame * frameSize)..], format);
            var right = channels > 1 ? ReadSample(source[(frame * frameSize + sampleSize)..], format) : left;
            BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(frame * 4), left);
            BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(frame * 4 + 2), right);
        }
        return result;
    }

    private static short ReadSample(ReadOnlySpan<byte> bytes, SampleFormat format) => format switch
    {
        SampleFormat.Float32 => FromFloat(BinaryPrimitives.ReadSingleLittleEndian(bytes)),
        SampleFormat.Int16 => BinaryPrimitives.ReadInt16LittleEndian(bytes),
        SampleFormat.Int24 => (short)(bytes[1] | bytes[2] << 8),
        _ => (short)(BinaryPrimitives.ReadInt32LittleEndian(bytes) >> 16),
    };

    private static short FromFloat(float value) =>
        (short)Math.Clamp(MathF.Round(value * 32768f), short.MinValue, short.MaxValue);
}
