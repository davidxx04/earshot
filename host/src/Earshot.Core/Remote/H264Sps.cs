namespace Earshot.Core.Remote;

/// <summary>
/// Adds to the sequence parameter set (SPS) of an H.264 stream the promise that pictures are never reordered. Without it, a
/// decoder has to assume they might be, and many of the phones keep several pictures before showing the first one: the result
/// of a tap only appears when later pictures push it out. Game streaming does the same, for the same reason.
/// </summary>
public static class H264Sps
{
    private const int SpsType = 7;

    /// <summary>
    /// The same SPS (with its NAL header, without start code) with <c>max_num_reorder_frames = 0</c>. Returned as it is if it
    /// already says so, has no VUI, or cannot be read.
    /// </summary>
    public static byte[] WithoutReordering(ReadOnlySpan<byte> nal)
    {
        if (nal.Length < 4 || (nal[0] & 0x1F) != SpsType)
        {
            return nal.ToArray();
        }
        try
        {
            return Rewrite(nal) ?? nal.ToArray();
        }
        catch (Exception e) when (e is IndexOutOfRangeException or InvalidDataException)
        {
            return nal.ToArray();
        }
    }

    private static byte[]? Rewrite(ReadOnlySpan<byte> nal)
    {
        var rbsp = Unescape(nal[1..]);
        var reader = new BitReader(rbsp);
        var profile = reader.Bits(8);
        reader.Bits(16); // constraint flags and level
        reader.Ue(); // seq_parameter_set_id
        if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
        {
            var chroma = reader.Ue();
            if (chroma == 3)
            {
                reader.Bits(1);
            }
            reader.Ue();
            reader.Ue();
            reader.Bits(1);
            if (reader.Bits(1) == 1)
            {
                for (var i = 0; i < (chroma == 3 ? 12 : 8); i++)
                {
                    if (reader.Bits(1) == 1)
                    {
                        SkipScalingList(reader, i < 6 ? 16 : 64);
                    }
                }
            }
        }
        reader.Ue(); // log2_max_frame_num_minus4
        var pocType = reader.Ue();
        if (pocType == 0)
        {
            reader.Ue();
        }
        else if (pocType == 1)
        {
            reader.Bits(1);
            reader.Se();
            reader.Se();
            var cycle = reader.Ue();
            for (var i = 0; i < cycle; i++)
            {
                reader.Se();
            }
        }
        var references = reader.Ue();
        reader.Bits(1);
        reader.Ue();
        reader.Ue();
        if (reader.Bits(1) == 0)
        {
            reader.Bits(1);
        }
        reader.Bits(1);
        if (reader.Bits(1) == 1)
        {
            reader.Ue();
            reader.Ue();
            reader.Ue();
            reader.Ue();
        }

        if (reader.Bits(1) == 0)
        {
            return null; // without VUI; the encoders of the host always write one, with the colors
        }
        if (reader.Bits(1) == 1 && reader.Bits(8) == 255)
        {
            reader.Bits(32);
        }
        if (reader.Bits(1) == 1)
        {
            reader.Bits(1);
        }
        if (reader.Bits(1) == 1)
        {
            reader.Bits(4);
            if (reader.Bits(1) == 1)
            {
                reader.Bits(24);
            }
        }
        if (reader.Bits(1) == 1)
        {
            reader.Ue();
            reader.Ue();
        }
        if (reader.Bits(1) == 1)
        {
            reader.Bits(32);
            reader.Bits(32);
            reader.Bits(1);
        }
        var nalHrd = reader.Bits(1) == 1;
        if (nalHrd)
        {
            SkipHrd(reader);
        }
        var vclHrd = reader.Bits(1) == 1;
        if (vclHrd)
        {
            SkipHrd(reader);
        }
        if (nalHrd || vclHrd)
        {
            reader.Bits(1);
        }
        reader.Bits(1); // pic_struct_present_flag
        var restrictionAt = reader.Position;
        if (reader.Bits(1) == 1)
        {
            reader.Bits(1);
            reader.Ue();
            reader.Ue();
            reader.Ue();
            reader.Ue();
            if (reader.Ue() == 0)
            {
                return null; // already promised
            }
        }
        var writer = new BitWriter();
        writer.Copy(rbsp, restrictionAt);
        writer.Bits(1, 1); // bitstream_restriction_flag
        writer.Bits(1, 1); // motion_vectors_over_pic_boundaries_flag
        writer.Ue(2); // max_bytes_per_pic_denom
        writer.Ue(1); // max_bits_per_mb_denom
        writer.Ue(16); // log2_max_mv_length_horizontal
        writer.Ue(16); // log2_max_mv_length_vertical
        writer.Ue(0); // max_num_reorder_frames
        writer.Ue(Math.Max(1, references)); // max_dec_frame_buffering
        writer.Bits(1, 1); // rbsp_stop_one_bit
        writer.Align();
        return [nal[0], .. Escape(writer.ToArray())];
    }

    private static void SkipScalingList(BitReader reader, int size)
    {
        var last = 8;
        var next = 8;
        for (var j = 0; j < size && next != 0; j++)
        {
            next = (last + reader.Se() + 256) % 256;
            last = next == 0 ? last : next;
        }
    }

    private static void SkipHrd(BitReader reader)
    {
        var count = reader.Ue() + 1;
        reader.Bits(8);
        for (var i = 0; i < count; i++)
        {
            reader.Ue();
            reader.Ue();
            reader.Bits(1);
        }
        reader.Bits(20);
    }

    /// <summary>Removes the emulation prevention bytes (00 00 03 → 00 00).</summary>
    private static byte[] Unescape(ReadOnlySpan<byte> data)
    {
        var output = new List<byte>(data.Length);
        var zeros = 0;
        foreach (var b in data)
        {
            if (zeros >= 2 && b == 3)
            {
                zeros = 0;
                continue;
            }
            zeros = b == 0 ? zeros + 1 : 0;
            output.Add(b);
        }
        return [.. output];
    }

    /// <summary>Adds them back, so no start code appears inside.</summary>
    private static byte[] Escape(ReadOnlySpan<byte> data)
    {
        var output = new List<byte>(data.Length + 4);
        var zeros = 0;
        foreach (var b in data)
        {
            if (zeros >= 2 && b <= 3)
            {
                output.Add(3);
                zeros = 0;
            }
            zeros = b == 0 ? zeros + 1 : 0;
            output.Add(b);
        }
        return [.. output];
    }

    private sealed class BitReader(byte[] data)
    {
        public int Position { get; private set; }

        public int Bits(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                if (Position >= data.Length * 8)
                {
                    throw new InvalidDataException("SPS too short");
                }
                value = value << 1 | data[Position >> 3] >> (7 - (Position & 7)) & 1;
                Position++;
            }
            return value;
        }

        public int Ue()
        {
            var zeros = 0;
            while (Bits(1) == 0)
            {
                if (++zeros > 31)
                {
                    throw new InvalidDataException("Broken Exp-Golomb code");
                }
            }
            return (int)((1L << zeros) - 1 + (zeros == 0 ? 0 : Bits(zeros)));
        }

        public int Se()
        {
            var value = Ue();
            return value % 2 == 1 ? (value + 1) / 2 : -(value / 2);
        }
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _bits;

        public void Bits(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                if (_bits % 8 == 0)
                {
                    _bytes.Add(0);
                }
                if ((value >> i & 1) == 1)
                {
                    _bytes[^1] |= (byte)(0x80 >> (_bits % 8));
                }
                _bits++;
            }
        }

        public void Ue(int value)
        {
            var coded = value + 1;
            var length = 32 - int.LeadingZeroCount(coded);
            Bits(0, length - 1);
            Bits(coded, length);
        }

        /// <summary>The first bits of another buffer, as they are.</summary>
        public void Copy(byte[] data, int bits)
        {
            for (var i = 0; i < bits; i++)
            {
                Bits(data[i >> 3] >> (7 - (i & 7)) & 1, 1);
            }
        }

        public void Align()
        {
            while (_bits % 8 != 0)
            {
                Bits(0, 1);
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
