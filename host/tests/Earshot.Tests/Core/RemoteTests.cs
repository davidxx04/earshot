using Earshot.Core.Remote;
using Microsoft.Extensions.Time.Testing;

namespace Earshot.Tests.Core;

public class CoordinateMapperTests
{
    private static readonly PixelRect Area = new(100, 50, 800, 600);

    [Theory]
    [InlineData(0, 0, 100, 50)]
    [InlineData(0.5, 0.5, 500, 350)]
    [InlineData(1, 1, 899, 649)]
    [InlineData(0.999999, 0.999999, 899, 649)]
    public void Maps_the_client_area(double x, double y, int pixelX, int pixelY) =>
        Assert.Equal((pixelX, pixelY), CoordinateMapper.ToPixels(x, y, Area));

    [Theory]
    [InlineData(-0.0001, 0.5)]
    [InlineData(0.5, 1.0001)]
    [InlineData(double.NaN, 0.5)]
    [InlineData(0.5, double.PositiveInfinity)]
    public void Outside_is_ignored(double x, double y) => Assert.Null(CoordinateMapper.ToPixels(x, y, Area));

    [Fact]
    public void A_window_without_area_is_ignored() => Assert.Null(CoordinateMapper.ToPixels(0.5, 0.5, new PixelRect(0, 0, 0, 100)));

    /// <summary>
    /// The same point of the window has to land on the same control whatever the scale of its monitor, because the rectangles
    /// are physical pixels.
    /// </summary>
    [Theory]
    [InlineData(1.00)]
    [InlineData(1.25)]
    [InlineData(1.50)]
    [InlineData(2.00)]
    public void Lands_on_the_same_control_at_every_dpi(double scale)
    {
        // A window of 560x400 with a button at 20,20 160x60, in the logical units of a program.
        var client = new PixelRect((int)(160 * scale), (int)(110 * scale), (int)(560 * scale), (int)(400 * scale));
        var button = new PixelRect((int)(20 * scale), (int)(20 * scale), (int)(160 * scale), (int)(60 * scale));
        for (var x = 21; x < 179; x += 7)
        {
            for (var y = 21; y < 79; y += 7)
            {
                var (pixelX, pixelY) = CoordinateMapper.ToPixels(x / 560.0, y / 400.0, client)!.Value;
                Assert.True(button.Contains(pixelX - client.Left, pixelY - client.Top), $"{x},{y} at {scale}");
            }
        }
    }

    /// <summary>What SendInput receives has to give back exactly the same pixel, in any arrangement of monitors.</summary>
    [Theory]
    [InlineData(0, 0, 1920, 1080)] // laptop at 100 %, 125 %, 150 % or 200 %: pixels are pixels
    [InlineData(0, 0, 3840, 2160)] // 4K alone
    [InlineData(0, 0, 5760, 2160)] // laptop and 4K on the right
    [InlineData(-3840, 0, 5760, 2160)] // 4K on the left
    [InlineData(-1920, -2160, 5760, 3240)] // above and to the left
    public void Absolute_coordinates_come_back_to_the_same_pixel(int left, int top, int width, int height)
    {
        var desktop = new PixelRect(left, top, width, height);
        for (var x = desktop.Left; x < desktop.Right; x += 37)
        {
            for (var y = desktop.Top; y < desktop.Bottom; y += 41)
            {
                var (absoluteX, absoluteY) = CoordinateMapper.ToAbsolute(x, y, desktop);
                Assert.InRange(absoluteX, 0, 65535);
                Assert.InRange(absoluteY, 0, 65535);
                Assert.Equal((x, y), CoordinateMapper.FromAbsolute(absoluteX, absoluteY, desktop));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_corners_of_the_desktop_are_reachable(int corner)
    {
        var desktop = new PixelRect(-1920, -100, 5760, 2260);
        var (x, y) = corner == 0 ? (desktop.Left, desktop.Top) : (desktop.Right - 1, desktop.Bottom - 1);
        var absolute = CoordinateMapper.ToAbsolute(x, y, desktop);
        Assert.Equal((x, y), CoordinateMapper.FromAbsolute(absolute.X, absolute.Y, desktop));
    }
}

public class WheelMapperTests
{
    private static readonly PixelRect Area = new(0, 0, 1000, 800);
    private readonly WheelMapper _wheel = new();

    [Fact]
    public void The_content_follows_the_finger()
    {
        Assert.True(_wheel.Add(0, 0.1, Area, 1).Vertical > 0); // finger down: content down, wheel up
        Assert.True(_wheel.Add(0, -0.1, Area, 1).Vertical < 0);
        Assert.True(_wheel.Add(-0.1, 0, Area, 1).Horizontal > 0); // finger left: content left, wheel right
        Assert.True(_wheel.Add(0.1, 0, Area, 1).Horizontal < 0);
    }

    [Fact]
    public void Moves_as_much_as_the_finger() => Assert.Equal(120, _wheel.Add(0, 100 / 800.0, Area, 1).Vertical);

    [Fact]
    public void Takes_the_scale_into_account() => Assert.Equal(60, _wheel.Add(0, 100 / 800.0, Area, 2).Vertical);

    [Fact]
    public void Small_movements_add_up()
    {
        var total = Enumerable.Range(0, 1000).Sum(_ => _wheel.Add(0, 0.1 / 800, Area, 1).Vertical);
        Assert.InRange(total, 119, 120);
    }

    [Theory]
    [InlineData(double.NaN, 0, 1)]
    [InlineData(0, double.NegativeInfinity, 1)]
    [InlineData(0, 0.5, 0)]
    public void Ignores_nonsense(double dx, double dy, double scale) => Assert.Equal((0, 0), _wheel.Add(dx, dy, Area, scale));

    [Fact]
    public void Limits_exaggerated_movements() => Assert.Equal(960, _wheel.Add(0, 1e9, Area, 1).Vertical);
}

public class FrameGateTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly FrameGate _gate;

    public FrameGateTests() => _gate = new FrameGate(_clock);

    [Fact]
    public void Waits_for_the_phone()
    {
        for (var i = 0; i < FrameGate.MaxInFlight; i++)
        {
            Assert.True(_gate.CanSend);
            _gate.OnSent(isNew: true);
        }
        Assert.False(_gate.CanSend);
        _gate.OnAcknowledged(1);
        Assert.True(_gate.CanSend);
    }

    [Fact]
    public void Sends_nothing_in_the_background()
    {
        _gate.OnSent(isNew: true);
        _gate.Paused = true;
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_gate.CanSend);
        Assert.False(_gate.ShouldSettle);
        _gate.Paused = false;
        Assert.True(_gate.CanSend);
    }

    [Fact]
    public void Repeats_the_last_picture_a_few_times_and_then_stops()
    {
        _gate.OnSent(isNew: true);
        uint seen = 1;
        for (var i = 0; i < FrameGate.SettleFrames; i++)
        {
            Assert.False(_gate.ShouldSettle);
            _clock.Advance(FrameGate.SettleDelay);
            Assert.True(_gate.ShouldSettle);
            _gate.OnSent(isNew: false);
            _gate.OnAcknowledged(++seen);
        }
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.False(_gate.ShouldSettle);
    }

    [Fact]
    public void Wrong_acknowledgements_are_ignored()
    {
        _gate.OnSent(isNew: true);
        _gate.OnAcknowledged(999);
        for (var i = 1; i < FrameGate.MaxInFlight; i++)
        {
            _gate.OnSent(isNew: true);
        }
        Assert.False(_gate.CanSend);
        _gate.OnAcknowledged(3);
        _gate.OnAcknowledged(1); // late
        Assert.True(_gate.CanSend);
    }

    [Fact]
    public void A_restarted_encoder_does_not_leave_it_blocked()
    {
        for (var i = 0; i < FrameGate.MaxInFlight; i++)
        {
            _gate.OnSent(isNew: true);
        }
        _gate.OnEncoderRestarted(delivered: 0);
        Assert.True(_gate.CanSend);
    }
}

public class LockWatchTests
{
    private readonly FakeTimeProvider _clock = new();
    private bool _locked;
    private int _asked;

    [Fact]
    public void Tells_when_it_is_locked_and_unlocked()
    {
        var watch = Create();
        Assert.False(watch.Changed());
        _locked = true;
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(watch.Changed());
        Assert.True(watch.IsLocked);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(watch.Changed());
        _locked = false;
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(watch.Changed());
        Assert.False(watch.IsLocked);
    }

    [Fact]
    public void It_may_be_locked_from_the_start()
    {
        _locked = true;
        var watch = Create();
        Assert.True(watch.Changed());
        Assert.True(watch.IsLocked);
    }

    [Fact]
    public void Windows_is_not_asked_all_the_time()
    {
        var watch = Create();
        for (var i = 0; i < 30; i++)
        {
            watch.Changed();
            _clock.Advance(TimeSpan.FromMilliseconds(33));
        }
        Assert.Equal(1, _asked);
        _clock.Advance(TimeSpan.FromMilliseconds(33));
        watch.Changed();
        Assert.Equal(2, _asked);
    }

    private LockWatch Create() => new(
        () =>
        {
            _asked++;
            return _locked;
        },
        _clock);
}

public class FlvReaderTests
{
    private static readonly byte[] Sps = [0x67, 0x4D, 0x40, 0x20, 0x01];
    private static readonly byte[] Pps = [0x68, 0xEE];

    [Fact]
    public void Converts_to_annex_b_with_the_parameter_sets_before_key_pictures()
    {
        var reader = new FlvReader();
        var frames = reader.Push(Join(Header(), Configuration(), Picture(key: true, [0x65, 1, 2, 3]), Picture(key: false, [0x41, 9])));
        Assert.Equal("avc1.4d4020", reader.Codec);
        Assert.Equal(2, frames.Count);
        Assert.True(frames[0].IsKey);
        Assert.Equal(Join([0, 0, 0, 1], Sps, [0, 0, 0, 1], Pps, [0, 0, 0, 1, 0x65, 1, 2, 3]), frames[0].Data);
        Assert.False(frames[1].IsKey);
        Assert.Equal([0, 0, 0, 1, 0x41, 9], frames[1].Data);
    }

    [Fact]
    public void Gives_the_same_byte_by_byte()
    {
        var reader = new FlvReader();
        var stream = Join(Header(), Configuration(), Picture(key: true, [0x65, 1]), Picture(key: false, [0x41]), Picture(key: false, [0x41, 2]));
        Assert.Equal(3, stream.SelectMany(b => reader.Push([b])).Count());
    }

    [Fact]
    public void A_complete_picture_does_not_wait_for_the_next_one()
    {
        var reader = new FlvReader();
        reader.Push(Join(Header(), Configuration()));
        Assert.Single(reader.Push(Picture(key: true, [0x65])));
    }

    [Fact]
    public void Ignores_what_is_not_a_picture()
    {
        var reader = new FlvReader();
        var frames = reader.Push(Join(Header(), Tag(18, [1, 2, 3]), Configuration(), Tag(9, [0x17, 2, 0, 0, 0])));
        Assert.Empty(frames);
    }

    [Fact]
    public void Grows_with_big_pictures()
    {
        var reader = new FlvReader();
        var big = new byte[3_000_000];
        big[0] = 0x65;
        var frames = reader.Push(Join(Header(), Configuration(), Picture(key: true, big)));
        Assert.Equal(3_000_000 + 4 + 4 + Sps.Length + 4 + Pps.Length, frames.Single().Data.Length);
    }

    [Fact]
    public void Rejects_broken_pictures()
    {
        var reader = new FlvReader();
        reader.Push(Join(Header(), Configuration()));
        Assert.Throws<InvalidDataException>(() => reader.Push(Tag(9, [0x27, 1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0x7F, 1])));
    }

    private static byte[] Header() => [(byte)'F', (byte)'L', (byte)'V', 1, 1, 0, 0, 0, 9, 0, 0, 0, 0];

    private static byte[] Configuration() => Tag(9, Join(
        [0x17, 0, 0, 0, 0], [1, Sps[1], Sps[2], Sps[3], 0xFF, 0xE1, 0, (byte)Sps.Length], Sps, [1, 0, (byte)Pps.Length], Pps));

    private static byte[] Picture(bool key, byte[] unit) => Tag(9, Join(
        [(byte)(key ? 0x17 : 0x27), 1, 0, 0, 0], [(byte)(unit.Length >> 24), (byte)(unit.Length >> 16), (byte)(unit.Length >> 8), (byte)unit.Length], unit));

    private static byte[] Tag(byte type, byte[] data) => Join(
        [type, (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length, 0, 0, 0, 0, 0, 0, 0], data, [0, 0, 0, 0]);

    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

public class VideoProfileTests
{
    [Theory]
    [InlineData(1280, 800, 1280, 800)]
    [InlineData(1281, 801, 1280, 800)]
    [InlineData(3840, 2160, 2560, 1440)]
    [InlineData(2560, 1440, 2560, 1440)]
    [InlineData(5120, 1441, 2560, 720)]
    [InlineData(1, 1, 2, 2)]
    public void Output_sizes_are_even_and_limited(int width, int height, int outWidth, int outHeight) =>
        Assert.Equal((outWidth, outHeight), VideoProfile.OutputSize(width, height, VideoQuality.Max));

    [Theory]
    [InlineData(VideoQuality.High, 2560, 1600, 1600, 1000)]
    [InlineData(VideoQuality.Saver, 2560, 1600, 1280, 800)]
    [InlineData(VideoQuality.Saver, 1000, 700, 1000, 700)]
    public void Lower_qualities_send_smaller_pictures(VideoQuality quality, int width, int height, int outWidth, int outHeight) =>
        Assert.Equal((outWidth, outHeight), VideoProfile.OutputSize(width, height, quality));

    [Fact]
    public void Each_quality_costs_less_than_the_one_above()
    {
        Assert.True(VideoProfile.LimitsOf(VideoQuality.Saver).Kbps < VideoProfile.LimitsOf(VideoQuality.High).Kbps);
        Assert.True(VideoProfile.LimitsOf(VideoQuality.High).Kbps < VideoProfile.LimitsOf(VideoQuality.Max).Kbps);
    }

    [Theory]
    [InlineData("""{"type":"start","quality":"max"}""", VideoQuality.Max)]
    [InlineData("""{"type":"quality","quality":"saver"}""", VideoQuality.Saver)]
    [InlineData("""{"type":"start","metered":true}""", VideoQuality.Saver)]
    [InlineData("""{"type":"start","metered":false}""", VideoQuality.High)]
    [InlineData("""{"type":"start","quality":"ultra"}""", VideoQuality.High)]
    public void The_phone_chooses_the_quality(string json, VideoQuality expected) =>
        Assert.Equal(expected, RemoteMessage.Parse(json)!.VideoQuality);

    [Fact]
    public void Tries_the_encoders_in_order() =>
        Assert.Equal(["h264_nvenc", "h264_qsv", "h264_mf", "libx264"], VideoProfile.Candidates.Select(c => c.Codec));

    [Fact]
    public void Every_encoder_is_set_up_for_low_latency()
    {
        foreach (var profile in VideoProfile.Candidates)
        {
            var arguments = profile.FfmpegArguments(1280, 800, VideoQuality.High);
            Assert.Equal("0", arguments[arguments.ToList().IndexOf("-bf") + 1]);
            Assert.Contains("passthrough", arguments);
            Assert.DoesNotContain("nobuffer", arguments); // it makes FFmpeg drop the first picture
        }
    }
}

public class RemoteMessageTests
{
    [Fact]
    public void Reads_the_messages_of_the_phone()
    {
        var tap = RemoteMessage.Parse("""{"type":"tap","x":0.25,"y":0.75}""")!;
        Assert.Equal(("tap", 0.25, 0.75), (tap.Type, tap.X, tap.Y));
        Assert.Equal(7u, RemoteMessage.Parse("""{"type":"ack","seq":7}""")!.Seq);
    }

    [Fact]
    public void Without_coordinates_nothing_is_clicked()
    {
        var tap = RemoteMessage.Parse("""{"type":"tap"}""")!;
        Assert.Null(CoordinateMapper.ToPixels(tap.X, tap.Y, new PixelRect(0, 0, 100, 100)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"type":""}""")]
    [InlineData("""{"type":"tap","x":"left"}""")]
    [InlineData("""{"type":"ack","seq":-1}""")]
    public void Rejects_what_it_does_not_understand(string json) => Assert.Null(RemoteMessage.Parse(json));

    [Fact]
    public void Rejects_texts_that_are_too_long() =>
        Assert.Null(RemoteMessage.Parse($$"""{"type":"text","text":"{{new string('x', RemoteMessage.MaxTextLength + 1)}}"}"""));
}

public class H264SpsTests
{
    // Real SPS, 1600x900, from the encoders that the host uses.
    private const string Nvenc = "674d402895b01901cfe7c05a808080a000007d00001d4c1c000007a12000005f5e11779705";
    private const string Software = "674d4028da01901cfe7c05a808080a000003000200000300791e306540";
    private const string Windows = "6742c02895a01901cfe784000003000400000300f03682211a80";

    [Fact]
    public void Promises_that_pictures_are_not_reordered() => Assert.Equal(
        Nvenc[..^2] + "07682211b8", // bitstream_restriction: max_num_reorder_frames 0, max_dec_frame_buffering 2
        Convert.ToHexStringLower(H264Sps.WithoutReordering(Convert.FromHexString(Nvenc))));

    [Fact]
    public void Patching_twice_changes_nothing()
    {
        var once = H264Sps.WithoutReordering(Convert.FromHexString(Nvenc));
        Assert.Equal(once, H264Sps.WithoutReordering(once));
    }

    [Theory]
    [InlineData(Software)] // they already say so
    [InlineData(Windows)]
    [InlineData("674d4020")] // too short to read
    [InlineData("68ee3c80")] // not an SPS
    public void Leaves_alone_what_it_does_not_need_to_change(string unit) =>
        Assert.Equal(unit, Convert.ToHexStringLower(H264Sps.WithoutReordering(Convert.FromHexString(unit))));
}

public class TextFieldTests
{
    [Theory]
    [InlineData(TextField.Edit, null, true)]
    [InlineData(TextField.Edit, false, true)]
    [InlineData(TextField.Edit, true, false)]
    [InlineData(TextField.Document, false, true)]
    [InlineData(TextField.Document, true, false)]
    [InlineData(TextField.Document, null, false)]
    [InlineData(50000, false, false)] // a button
    [InlineData(50003, false, false)] // a combo box: its edit gets the focus, not the box
    public void Tells_the_controls_to_write_in(int controlType, bool? readOnly, bool writable) =>
        Assert.Equal(writable, TextField.IsWritable(controlType, readOnly));

    [Theory]
    [InlineData("Chrome_RenderWidgetHostHWND", true)]
    [InlineData("Chrome_WidgetWin_1", true)]
    [InlineData("Edit", false)]
    [InlineData("", false)]
    public void Asks_only_the_caret_of_some_programs(string focusClass, bool onlyCaret) =>
        Assert.Equal(onlyCaret, TextField.AsksOnlyTheCaret(focusClass));
}
