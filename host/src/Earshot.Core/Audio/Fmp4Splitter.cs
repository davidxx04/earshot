using System.Buffers.Binary;
using System.Text;

namespace Earshot.Core.Audio;

/// <summary>
/// Cuts the byte stream that FFmpeg writes into the pieces a listener needs: the header (ftyp + moov), which every new
/// listener gets first, and the fragments (moof + mdat), where a listener can start at any moment.
/// </summary>
public sealed class Fmp4Splitter
{
    private readonly List<byte> _pending = [];
    private readonly List<byte> _header = [];

    /// <summary>Header bytes, or null until it has been received completely.</summary>
    public byte[]? Header { get; private set; }

    /// <summary>Adds bytes and returns the fragments that are now complete.</summary>
    public IReadOnlyList<byte[]> Push(ReadOnlySpan<byte> data)
    {
        _pending.AddRange(data);
        var fragments = new List<byte[]>();
        while (TryReadBox(0, out var type, out var length))
        {
            if (type == "moof")
            {
                // A fragment is the moof plus the mdat that follows it.
                if (!TryReadBox(length, out _, out var dataLength))
                {
                    break;
                }
                fragments.Add(Take(length + dataLength));
            }
            else
            {
                var box = Take(length);
                if (type is "ftyp" or "moov")
                {
                    _header.AddRange(box);
                }
                if (type == "moov")
                {
                    Header = _header.ToArray();
                }
            }
        }
        return fragments;
    }

    /// <summary>Looks at the box that starts at an offset. False if it is not complete yet.</summary>
    private bool TryReadBox(int offset, out string type, out int length)
    {
        type = "";
        length = 0;
        if (_pending.Count < offset + 8)
        {
            return false;
        }
        Span<byte> start = [.. _pending.GetRange(offset, 8)];
        var size = BinaryPrimitives.ReadUInt32BigEndian(start);
        if (size is < 8 or > 64 * 1024 * 1024)
        {
            throw new InvalidDataException($"Unexpected MP4 box size {size}");
        }
        type = Encoding.ASCII.GetString(start[4..]);
        length = (int)size;
        return _pending.Count >= offset + length;
    }

    private byte[] Take(int count)
    {
        var bytes = _pending.GetRange(0, count).ToArray();
        _pending.RemoveRange(0, count);
        return bytes;
    }
}
