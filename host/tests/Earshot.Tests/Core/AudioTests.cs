using System.Buffers.Binary;
using System.Text;
using Earshot.Core.Audio;
using Microsoft.Extensions.Time.Testing;

namespace Earshot.Tests.Core;

public class Fmp4SplitterTests
{
    [Fact]
    public void Separates_the_header_from_the_fragments()
    {
        var splitter = new Fmp4Splitter();
        var stream = Join(Box("ftyp", 12), Box("moov", 300), Box("moof", 50), Box("mdat", 900), Box("moof", 60), Box("mdat", 800));

        var fragments = splitter.Push(stream);

        Assert.Equal(312 + 16, splitter.Header!.Length);
        Assert.Equal([50 + 900 + 16, 60 + 800 + 16], fragments.Select(f => f.Length));
    }

    [Fact]
    public void Gives_the_same_result_byte_by_byte()
    {
        var splitter = new Fmp4Splitter();
        var stream = Join(Box("ftyp", 12), Box("moov", 30), Box("moof", 50), Box("mdat", 90), Box("moof", 60), Box("mdat", 80));

        var fragments = stream.SelectMany(b => splitter.Push([b])).ToList();

        Assert.Equal(2, fragments.Count);
        Assert.Equal("moof", Encoding.ASCII.GetString(fragments[1], 4, 4));
        Assert.Equal(58, splitter.Header!.Length);
    }

    [Fact]
    public void A_fragment_is_not_delivered_until_its_data_is_complete()
    {
        var splitter = new Fmp4Splitter();
        splitter.Push(Join(Box("ftyp", 12), Box("moov", 30)));

        Assert.Empty(splitter.Push(Box("moof", 50)));
        Assert.Single(splitter.Push(Box("mdat", 10)));
    }

    [Fact]
    public void Rejects_something_that_is_not_mp4()
    {
        Assert.Throws<InvalidDataException>(() => new Fmp4Splitter().Push("\0\0\0\u0001hello world"u8));
    }

    private static byte[] Box(string type, int contentLength)
    {
        var box = new byte[8 + contentLength];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type, box.AsSpan(4));
        return box;
    }

    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

public class SilenceFillerTests
{
    private const int Rate = 48000;
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void Adds_nothing_while_audio_arrives()
    {
        var filler = new SilenceFiller(_clock, Rate);
        for (var i = 0; i < 100; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(40));
            filler.OnAudio();
            Assert.Equal(0, filler.BytesOfSilenceNeeded());
        }
    }

    [Fact]
    public void Fills_in_real_time_when_nothing_arrives()
    {
        var filler = new SilenceFiller(_clock, Rate);
        var bytes = 0L;
        for (var i = 0; i < 200; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(50));
            bytes += filler.BytesOfSilenceNeeded();
        }
        var seconds = bytes / 4.0 / Rate;
        Assert.InRange(seconds, 9.7, 10.0);
    }

    [Fact]
    public void After_the_pc_has_been_asleep_it_does_not_fill_the_whole_night()
    {
        var filler = new SilenceFiller(_clock, Rate);
        _clock.Advance(TimeSpan.FromHours(9));
        Assert.InRange(filler.BytesOfSilenceNeeded() / 4.0 / Rate, 0.5, 1);
        _clock.Advance(TimeSpan.FromMilliseconds(50));
        Assert.InRange(filler.BytesOfSilenceNeeded() / 4.0 / Rate, 0, 0.2);
    }

    [Fact]
    public void Always_writes_whole_samples()
    {
        var filler = new SilenceFiller(_clock, 44100);
        _clock.Advance(TimeSpan.FromMilliseconds(333));
        Assert.Equal(0, filler.BytesOfSilenceNeeded() % 4);
    }

    [Fact]
    public void Does_not_add_silence_twice_when_audio_comes_back()
    {
        var filler = new SilenceFiller(_clock, Rate);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(filler.BytesOfSilenceNeeded() > 0);
        filler.OnAudio();
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, filler.BytesOfSilenceNeeded());
    }
}

public class PcmConverterTests
{
    [Fact]
    public void Converts_float_and_clamps()
    {
        var source = new byte[16];
        BinaryPrimitives.WriteSingleLittleEndian(source, 0.5f);
        BinaryPrimitives.WriteSingleLittleEndian(source.AsSpan(4), -2f);
        BinaryPrimitives.WriteSingleLittleEndian(source.AsSpan(8), 1f);
        BinaryPrimitives.WriteSingleLittleEndian(source.AsSpan(12), 0f);

        Assert.Equal([16384, short.MinValue, short.MaxValue, 0], Samples(PcmConverter.ToStereo16(source, PcmConverter.SampleFormat.Float32, 2)));
    }

    [Fact]
    public void Duplicates_mono()
    {
        byte[] source = [0x10, 0x00, 0x20, 0x00];
        Assert.Equal([16, 16, 32, 32], Samples(PcmConverter.ToStereo16(source, PcmConverter.SampleFormat.Int16, 1)));
    }

    [Fact]
    public void Keeps_the_front_channels_of_surround()
    {
        var source = new byte[12];
        for (var i = 0; i < 6; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(i * 2), (short)(i + 1));
        }
        Assert.Equal([1, 2], Samples(PcmConverter.ToStereo16(source, PcmConverter.SampleFormat.Int16, 6)));
    }

    [Fact]
    public void Converts_24_and_32_bits()
    {
        byte[] bits24 = [0xFF, 0x34, 0x12, 0x00, 0x00, 0x80];
        Assert.Equal([0x1234, short.MinValue], Samples(PcmConverter.ToStereo16(bits24, PcmConverter.SampleFormat.Int24, 2)));
        byte[] bits32 = [0xFF, 0xFF, 0x34, 0x12, 0, 0, 0, 0x80];
        Assert.Equal([0x1234, short.MinValue], Samples(PcmConverter.ToStereo16(bits32, PcmConverter.SampleFormat.Int32, 2)));
    }

    [Fact]
    public void Ignores_an_incomplete_frame()
    {
        Assert.Equal(4, PcmConverter.ToStereo16(new byte[7], PcmConverter.SampleFormat.Int16, 2).Length);
    }

    private static int[] Samples(byte[] pcm) =>
        Enumerable.Range(0, pcm.Length / 2).Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 2))).ToArray();
}

public class AudioProfileTests
{
    [Theory]
    [InlineData("max", AudioQuality.Max)]
    [InlineData("high", AudioQuality.High)]
    [InlineData("saver", AudioQuality.Saver)]
    public void Finds_profiles_by_name(string name, AudioQuality quality) => Assert.Equal(quality, AudioProfile.ByName(name)!.Quality);

    [Theory]
    [InlineData("MAX")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_unknown_names(string? name) => Assert.Null(AudioProfile.ByName(name));

    [Fact]
    public void Uses_the_right_codec_and_bitrate()
    {
        Assert.Contains("flac", AudioProfile.Max.FfmpegArguments(44100));
        Assert.Contains("44100", AudioProfile.Max.FfmpegArguments(44100));
        Assert.Contains("192k", AudioProfile.High.FfmpegArguments(48000));
        Assert.Contains("96k", AudioProfile.Saver.FfmpegArguments(48000));
    }
}

public class AutoLevelTests
{
    private const int Rate = 48000;

    [Fact]
    public void A_quiet_player_is_raised_to_just_below_the_top()
    {
        var level = new AutoLevel(Rate);
        var pcm = Tone(amplitude: 4000, seconds: 1);

        level.Apply(pcm);

        Assert.InRange(Peak(pcm), AutoLevel.Ceiling - 1, AutoLevel.Ceiling + 1);
        Assert.Equal((double)AutoLevel.Ceiling / 4000, level.Gain, 3);
    }

    [Fact]
    public void Audio_at_full_volume_passes_as_it_is()
    {
        var level = new AutoLevel(Rate);
        var pcm = Tone(amplitude: 32000, seconds: 10);
        var original = pcm.ToArray();

        level.Apply(pcm);

        Assert.Equal(1, level.Gain);
        Assert.Equal(original.AsSpan(Rate * 4).ToArray(), pcm.AsSpan(Rate * 4).ToArray()); // after the first moment
    }

    [Fact]
    public void A_louder_moment_never_passes_the_top()
    {
        var level = new AutoLevel(Rate);
        var quiet = Tone(amplitude: 2000, seconds: 2);
        var loud = Tone(amplitude: 16000, seconds: 1);

        level.Apply(quiet);
        level.Apply(loud);

        Assert.True(Peak(loud) <= AutoLevel.Ceiling);
        Assert.InRange(level.Gain, 1.9, 2.0);
    }

    [Fact]
    public void After_a_quiet_while_the_gain_goes_up_slowly()
    {
        var level = new AutoLevel(Rate);
        level.Apply(Tone(amplitude: 16000, seconds: 1));
        var settled = level.Gain;

        level.Apply(Tone(amplitude: 1000, seconds: 3));
        Assert.Equal(settled, level.Gain); // still within the hold

        level.Apply(Tone(amplitude: 1000, seconds: 3));
        Assert.InRange(20 * Math.Log10(level.Gain / settled), 2, 4); // about 1.5 dB per second after the hold
    }

    private static byte[] Tone(int amplitude, double seconds)
    {
        var frames = (int)(Rate * seconds);
        var pcm = new byte[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)Math.Round(amplitude * Math.Sin(2 * Math.PI * 440 * i / Rate));
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4), sample);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4 + 2), sample);
        }
        return pcm;
    }

    private static int Peak(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 2 <= pcm.Length; i += 2)
        {
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i))));
        }
        return peak;
    }
}
