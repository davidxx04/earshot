using System.Buffers.Binary;

namespace Earshot.Core.Tunnel;

/// <summary>
/// The phone and the PC talk over WebRTC data channels, and a message of a data channel is safe only up to 64 KB. A picture of the
/// remote view can be bigger, so every message travels in fragments: one byte of flags and at most 60 KB of data.
/// </summary>
public static class TunnelFrames
{
    public const int MaxFragmentData = 60 * 1024;

    /// <summary>The last fragment of a message.</summary>
    public const byte Final = 1;

    /// <summary>The message is text (UTF-8), as in a WebSocket.</summary>
    public const byte Text = 2;

    /// <summary>The fragments of one message. An empty message is one fragment with no data.</summary>
    public static IEnumerable<byte[]> Split(ReadOnlyMemory<byte> data, bool text)
    {
        var offset = 0;
        do
        {
            var length = Math.Min(MaxFragmentData, data.Length - offset);
            var last = offset + length == data.Length;
            var fragment = new byte[length + 1];
            fragment[0] = (byte)((last ? Final : 0) | (text ? Text : 0));
            data.Span.Slice(offset, length).CopyTo(fragment.AsSpan(1));
            offset += length;
            yield return fragment;
        }
        while (offset < data.Length);
    }
}

/// <summary>Puts the fragments of a channel back together. One per channel and direction.</summary>
public sealed class Reassembler(int maxBytes)
{
    private readonly MemoryStream _buffer = new();

    /// <summary>True when <paramref name="fragment"/> completes a message.</summary>
    /// <exception cref="InvalidDataException">An empty fragment, or a message bigger than allowed.</exception>
    public bool Add(ReadOnlySpan<byte> fragment, out byte[] message, out bool text)
    {
        message = [];
        text = false;
        if (fragment.IsEmpty)
        {
            throw new InvalidDataException("Empty fragment");
        }
        if (_buffer.Length + fragment.Length - 1 > maxBytes)
        {
            _buffer.SetLength(0);
            throw new InvalidDataException("Message too big");
        }
        _buffer.Write(fragment[1..]);
        if ((fragment[0] & TunnelFrames.Final) == 0)
        {
            return false;
        }
        message = _buffer.ToArray();
        text = (fragment[0] & TunnelFrames.Text) != 0;
        _buffer.SetLength(0);
        return true;
    }
}

/// <summary>A request or a response of the "rpc" channel: a header in JSON, and the body as it is.</summary>
public static class Envelope
{
    public static byte[] Encode(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        var message = new byte[4 + header.Length + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, header.Length);
        header.CopyTo(message.AsSpan(4));
        body.CopyTo(message.AsSpan(4 + header.Length));
        return message;
    }

    /// <exception cref="InvalidDataException">The header does not fit in the message.</exception>
    public static (ReadOnlyMemory<byte> Header, ReadOnlyMemory<byte> Body) Decode(ReadOnlyMemory<byte> message)
    {
        if (message.Length < 4)
        {
            throw new InvalidDataException("Message too short");
        }
        var length = BinaryPrimitives.ReadInt32BigEndian(message.Span);
        if (length < 0 || length > message.Length - 4)
        {
            throw new InvalidDataException("Bad header length");
        }
        return (message.Slice(4, length), message[(4 + length)..]);
    }
}
