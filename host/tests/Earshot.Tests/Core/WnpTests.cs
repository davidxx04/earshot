using System.Net;
using Earshot.Core.Media;
using Microsoft.Extensions.Time.Testing;

namespace Earshot.Tests.Core;

public class WnpProtocolTests
{
    private static readonly MediaSnapshot Playing = new() { State = PlaybackState.Playing, DurationSeconds = 200 };
    private static readonly MediaSnapshot Paused = Playing with { State = PlaybackState.Paused };

    [Theory]
    [InlineData("TITLE Hello", "TITLE", "Hello")]
    [InlineData("TITLE Two words", "TITLE", "Two words")]
    [InlineData("TITLE ", "TITLE", "")]
    [InlineData("TITLE", "TITLE", "")]
    [InlineData("ARTIST A, B & C: D", "ARTIST", "A, B & C: D")]
    public void Splits_at_the_first_space(string message, string key, string value) => Assert.Equal((key, value), WnpProtocol.Parse(message));

    [Theory]
    [InlineData("0:00", 0)]
    [InlineData("3:07", 187)]
    [InlineData("1:02:03", 3723)]
    public void Reads_times(string text, double seconds) => Assert.Equal(seconds, WnpProtocol.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("a:b")]
    [InlineData("1:-2")]
    [InlineData("1:2:3:4")]
    [InlineData("NaN:NaN")]
    public void Rejects_broken_times(string text) => Assert.Null(WnpProtocol.ParseTime(text));

    [Fact]
    public void Play_and_pause_only_toggle_when_needed()
    {
        Assert.Null(WnpProtocol.Format(new MediaCommand(MediaCommandType.Play), Playing));
        Assert.Equal("TOGGLE_PLAYING", WnpProtocol.Format(new MediaCommand(MediaCommandType.Play), Paused));
        Assert.Equal("TOGGLE_PLAYING", WnpProtocol.Format(new MediaCommand(MediaCommandType.Pause), Playing));
        Assert.Null(WnpProtocol.Format(new MediaCommand(MediaCommandType.Pause), Paused));
    }

    [Theory]
    [InlineData(MediaCommandType.TogglePlayPause, null, "TOGGLE_PLAYING")]
    [InlineData(MediaCommandType.Next, null, "NEXT")]
    [InlineData(MediaCommandType.Previous, null, "PREVIOUS")]
    [InlineData(MediaCommandType.Seek, 50.0, "SET_POSITION 50:0.25")]
    [InlineData(MediaCommandType.Seek, 999.0, "SET_POSITION 999:1")]
    [InlineData(MediaCommandType.SetVolume, 42.4, "SET_VOLUME 42")]
    [InlineData(MediaCommandType.ToggleShuffle, null, "TOGGLE_SHUFFLE")]
    [InlineData(MediaCommandType.ToggleRepeat, null, "TOGGLE_REPEAT")]
    [InlineData(MediaCommandType.ToggleLike, null, "TOGGLE_THUMBS_UP")]
    public void Formats_every_command(MediaCommandType type, double? value, string message) =>
        Assert.Equal(message, WnpProtocol.Format(new MediaCommand(type, value), Playing));

    [Fact]
    public void Does_not_seek_without_a_duration() =>
        Assert.Null(WnpProtocol.Format(new MediaCommand(MediaCommandType.Seek, 5), Playing with { DurationSeconds = null }));

    [Fact]
    public void Announces_revision_1_as_the_player_expects()
    {
        // What the real integrations do with the first message.
        Assert.StartsWith("ADAPTER_VERSION ", WnpProtocol.Handshake);
        Assert.Equal("1", WnpProtocol.Handshake.Split(';')[1].Split(' ')[1]);
    }
}

public class WnpPlayerTests
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddYears(50));
    private readonly WnpPlayer _player;

    public WnpPlayerTests() => _player = new WnpPlayer(_clock);

    [Fact]
    public void Builds_the_whole_snapshot()
    {
        string[] messages =
        [
            "PLAYER Test player", "STATE PLAYING", "TITLE Night Train Home", "ARTIST The Quiet Platforms, Ida", "ALBUM Last Departure",
            "COVER https://example.com/a.jpg", "DURATION 3:34", "POSITION 1:02", "VOLUME 80", "RATING 5", "REPEAT ALL", "SHUFFLE true",
        ];
        Assert.All(messages, m => Assert.True(_player.Apply(m)));

        var snapshot = _player.ToSnapshot("key");
        Assert.Equal("bridge", snapshot.Source);
        Assert.Equal("Test player", snapshot.AppName);
        Assert.Equal("Night Train Home", snapshot.Title);
        Assert.Equal("The Quiet Platforms, Ida", snapshot.Artist);
        Assert.Equal("Last Departure", snapshot.Album);
        Assert.Equal("key", snapshot.CoverKey);
        Assert.Equal(PlaybackState.Playing, snapshot.State);
        Assert.Equal(214, snapshot.DurationSeconds);
        Assert.Equal(62, snapshot.PositionSeconds);
        Assert.Equal(_clock.GetUtcNow(), snapshot.PositionAt);
        Assert.Equal(80, snapshot.Volume);
        Assert.True(snapshot.Liked);
        Assert.Equal(RepeatMode.All, snapshot.Repeat);
        Assert.True(snapshot.Shuffle);
        Assert.Equal(
            new MediaCapabilities { PlayPause = true, Next = true, Previous = true, Seek = true, Shuffle = true, Repeat = true, Volume = true, Like = true },
            snapshot.Can);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("2", false)]
    [InlineData("3", true)]
    [InlineData("5", true)]
    public void Three_stars_or_more_is_a_like(string rating, bool liked)
    {
        _player.Apply($"RATING {rating}");
        Assert.Equal(liked, _player.Liked);
    }

    [Fact]
    public void Only_offers_what_it_has_seen()
    {
        _player.Apply("TITLE Something");
        var can = _player.ToSnapshot(null).Can;
        Assert.False(can.Seek);
        Assert.False(can.Like);
        Assert.False(can.Volume);
        Assert.False(can.Shuffle);
        Assert.False(can.Repeat);
        Assert.True(can.PlayPause);
    }

    [Theory]
    [InlineData("NOPE 1")]
    [InlineData("")]
    [InlineData("title lower case")]
    public void Ignores_what_it_does_not_know(string message) => Assert.False(_player.Apply(message));

    [Theory]
    [InlineData("VOLUME banana")]
    [InlineData("RATING")]
    [InlineData("DURATION x:y")]
    [InlineData("VOLUME 1e999")]
    public void Survives_broken_values(string message)
    {
        _player.Apply("VOLUME 30");
        _player.Apply("RATING 5");
        _player.Apply(message);
        Assert.Equal(30, _player.Volume);
        Assert.True(_player.Liked);
    }

    [Fact]
    public void Limits_the_length_of_the_texts()
    {
        _player.Apply("TITLE " + new string('x', 5000));
        Assert.Equal(WnpProtocol.MaxTextLength, _player.Title!.Length);
    }

    [Fact]
    public void Expects_to_be_obeyed_until_it_hears_otherwise()
    {
        _player.Apply("STATE PAUSED");
        _player.OnToggleSent();
        Assert.Equal(PlaybackState.Playing, _player.ExpectedState);
        Assert.Equal(PlaybackState.Paused, _player.State);
        _player.Apply("STATE PLAYING");
        _player.Apply("STATE PAUSED");
        Assert.Equal(PlaybackState.Paused, _player.ExpectedState);
    }

    [Fact]
    public void Stops_expecting_after_a_while()
    {
        _player.Apply("STATE PAUSED");
        _player.OnToggleSent();
        _clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(PlaybackState.Paused, _player.ExpectedState);
    }

    [Fact]
    public void Remembers_when_it_started_playing()
    {
        _player.Apply("STATE PLAYING");
        var first = _player.StartedPlayingAt;
        _clock.Advance(TimeSpan.FromSeconds(5));
        _player.Apply("STATE PLAYING");
        Assert.Equal(first, _player.StartedPlayingAt);
        _player.Apply("STATE PAUSED");
        _player.Apply("STATE PLAYING");
        Assert.Equal(_clock.GetUtcNow(), _player.StartedPlayingAt);
    }
}

public class MediaRouterTests
{
    private readonly StubController _bridge = new() { Current = new MediaSnapshot { Source = "bridge" } };
    private readonly StubController _system = new() { Current = new MediaSnapshot { Source = "system" }, IsAvailable = true };
    private readonly MediaRouter _router;

    public MediaRouterTests() => _router = new MediaRouter(_bridge, _system);

    [Fact]
    public async Task The_bridge_is_in_charge_while_a_player_is_connected()
    {
        _bridge.IsAvailable = true;
        Assert.Equal("bridge", _router.Current.Source);
        await _router.ExecuteAsync(new MediaCommand(MediaCommandType.Next));
        Assert.Single(_bridge.Commands);
        Assert.Empty(_system.Commands);
    }

    [Fact]
    public async Task Without_a_player_the_system_is_used()
    {
        Assert.Equal("system", _router.Current.Source);
        await _router.ExecuteAsync(new MediaCommand(MediaCommandType.Next));
        Assert.Single(_system.Commands);
    }

    [Fact]
    public async Task With_nothing_available_orders_go_nowhere()
    {
        _system.IsAvailable = false;
        Assert.False(_router.IsAvailable);
        Assert.Equal("none", _router.Current.Source);
        await _router.ExecuteAsync(new MediaCommand(MediaCommandType.Next));
        Assert.Empty(_system.Commands);
    }

    [Fact]
    public void Repeats_the_changes_of_both()
    {
        var changes = 0;
        _router.Changed += () => changes++;
        _bridge.RaiseChanged();
        _system.RaiseChanged();
        Assert.Equal(2, changes);
    }

    private sealed class StubController : IMediaController
    {
        public bool IsAvailable { get; set; }
        public MediaSnapshot Current { get; init; } = MediaSnapshot.Empty;
        public List<MediaCommand> Commands { get; } = [];
        public event Action? Changed;

        public Task ExecuteAsync(MediaCommand command)
        {
            Commands.Add(command);
            return Task.CompletedTask;
        }

        public void RaiseChanged() => Changed?.Invoke();
    }
}

public class MediaCommandTests
{
    [Theory]
    [InlineData("play", null, MediaCommandType.Play)]
    [InlineData("like", null, MediaCommandType.ToggleLike)]
    [InlineData("seek", 10.0, MediaCommandType.Seek)]
    [InlineData("volume", 100.0, MediaCommandType.SetVolume)]
    public void Accepts(string name, double? value, MediaCommandType type) => Assert.Equal(type, MediaCommand.Parse(name, value)!.Type);

    [Theory]
    [InlineData("explode", null)]
    [InlineData("seek", null)]
    [InlineData("seek", -1.0)]
    [InlineData("seek", double.NaN)]
    [InlineData("volume", 101.0)]
    [InlineData("volume", null)]
    public void Rejects(string name, double? value) => Assert.Null(MediaCommand.Parse(name, value));
}

public class CoverPolicyTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.100.1.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    public void Only_public_addresses(string address, bool allowed) => Assert.Equal(allowed, CoverPolicy.IsPublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("https://example.com/a.jpg", true)]
    [InlineData("http://example.com/a.jpg", true)]
    [InlineData("file:///c:/windows/win.ini", false)]
    [InlineData("https://user:pass@example.com/a.jpg", false)]
    [InlineData("a.jpg", false)]
    [InlineData(null, false)]
    public void Only_web_addresses(string? url, bool allowed) => Assert.Equal(allowed, CoverPolicy.IsUrlAllowed(url, out _));

    [Fact]
    public void Recognizes_images()
    {
        Assert.Equal("image/jpeg", CoverPolicy.DetectContentType([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/png", CoverPolicy.DetectContentType([0x89, 0x50, 0x4E, 0x47]));
        Assert.Null(CoverPolicy.DetectContentType("<svg>"u8));
        Assert.Null(CoverPolicy.DetectContentType([]));
    }
}
