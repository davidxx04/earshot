using System.Buffers.Binary;

namespace Earshot.Core.Remote;

/// <summary>One encoded picture in Annex B format.</summary>
public sealed record VideoFrame(bool IsKey, byte[] Data);

/// <summary>
/// Reads the FLV stream that FFmpeg writes and turns it into Annex B pictures. FLV is used because every tag says how
/// long it is: a picture can be sent as soon as it arrives, without waiting for the next one.
/// </summary>
public sealed class FlvReader
{
    private const int FileHeaderLength = 13; // 9 bytes of header plus the first "previous tag size"
    private const int TagHeaderLength = 11;
    private const int MaxTagLength = 32 * 1024 * 1024;
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    private byte[] _buffer = new byte[256 * 1024];
    private int _length;
    private bool _headerRead;
    private byte[] _parameterSets = [];

    /// <summary>WebCodecs codec string ("avc1.4d4020"), known after the first bytes.</summary>
    public string? Codec { get; private set; }

    /// <summary>Adds bytes and returns the pictures that are now complete.</summary>
    public IReadOnlyList<VideoFrame> Push(ReadOnlySpan<byte> data)
    {
        Append(data);
        var frames = new List<VideoFrame>();
        var offset = 0;
        if (!_headerRead)
        {
            if (_length < FileHeaderLength)
            {
                return frames;
            }
            _headerRead = true;
            offset = FileHeaderLength;
        }

        while (_length - offset >= TagHeaderLength)
        {
            var tag = _buffer.AsSpan(offset, _length - offset);
            var size = tag[1] << 16 | tag[2] << 8 | tag[3];
            if (size > MaxTagLength)
            {
                throw new InvalidDataException($"Unexpected FLV tag size {size}");
            }
            var total = TagHeaderLength + size + 4;
            if (tag.Length < total)
            {
                break;
            }
            if (tag[0] == 9 && size >= 5 && ReadVideo(tag.Slice(TagHeaderLength, size)) is { } frame)
            {
                frames.Add(frame);
            }
            offset += total;
        }

        Buffer.BlockCopy(_buffer, offset, _buffer, 0, _length - offset);
        _length -= offset;
        return frames;
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (_length + data.Length > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + data.Length));
        }
        data.CopyTo(_buffer.AsSpan(_length));
        _length += data.Length;
    }

    private VideoFrame? ReadVideo(ReadOnlySpan<byte> data)
    {
        var isKey = data[0] >> 4 == 1;
        var packetType = data[1];
        var body = data[5..];
        if (packetType == 0)
        {
            ReadConfiguration(body);
            return null;
        }
        if (packetType != 1)
        {
            return null; // end of sequence
        }

        using var output = new MemoryStream(body.Length + _parameterSets.Length + 64);
        if (isKey)
        {
            output.Write(_parameterSets);
        }
        while (body.Length >= 4)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(body);
            if (length < 0 || length > body.Length - 4)
            {
                throw new InvalidDataException("Broken H.264 unit");
            }
            output.Write(StartCode);
            output.Write(Patched(body.Slice(4, length)));
            body = body[(4 + length)..];
        }
        return new VideoFrame(isKey, output.ToArray());
    }

    /// <summary>Reads the parameter sets (SPS and PPS), which go before every key picture in Annex B.</summary>
    private void ReadConfiguration(ReadOnlySpan<byte> record)
    {
        using var output = new MemoryStream();
        var offset = 5;
        ReadSets(record, record[offset] & 0x1F, ref offset, output);
        ReadSets(record, record[offset], ref offset, output);
        _parameterSets = output.ToArray();
        Codec = $"avc1.{record[1]:x2}{record[2]:x2}{record[3]:x2}";
    }

    private static void ReadSets(ReadOnlySpan<byte> record, int count, ref int offset, MemoryStream output)
    {
        offset++;
        for (var i = 0; i < count; i++)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(record[offset..]);
            output.Write(StartCode);
            output.Write(Patched(record.Slice(offset + 2, length)));
            offset += 2 + length;
        }
    }

    /// <summary>The SPS says that pictures are never reordered, so phones show each one as soon as it is decoded.</summary>
    private static ReadOnlySpan<byte> Patched(ReadOnlySpan<byte> unit) =>
        unit.Length > 0 && (unit[0] & 0x1F) == 7 ? H264Sps.WithoutReordering(unit) : unit;
}
