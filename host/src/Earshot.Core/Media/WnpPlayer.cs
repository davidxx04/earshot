using System.Globalization;

namespace Earshot.Core.Media;

/// <summary>State of one player connected to the bridge, built from the messages it sends.</summary>
public sealed class WnpPlayer(TimeProvider clock)
{
    private static readonly MediaCapabilities FullCapabilities = new()
    {
        PlayPause = true,
        Next = true,
        Previous = true,
        Seek = true,
        Shuffle = true,
        Repeat = true,
        Volume = true,
        Like = true,
    };

    /// <summary>How long a play or pause is taken for granted while the player has not confirmed it.</summary>
    private static readonly TimeSpan ConfirmationTime = TimeSpan.FromSeconds(2);

    private (PlaybackState State, DateTimeOffset Until)? _expected;
    private double? _position;
    private DateTimeOffset _positionAt;
    private double? _duration;

    public string Name { get; private set; } = "";
    public string? Title { get; private set; }
    public string? Artist { get; private set; }
    public string? Album { get; private set; }
    public string? CoverUrl { get; private set; }
    public PlaybackState State { get; private set; }
    public int? Volume { get; private set; }
    public bool? Liked { get; private set; }
    public RepeatMode? Repeat { get; private set; }
    public bool? Shuffle { get; private set; }

    /// <summary>
    /// The state it will have when it obeys what it was just told. The protocol only has a toggle, so without this two
    /// orders to play in a row (the phone and the automatic resume) would cancel each other.
    /// </summary>
    public PlaybackState ExpectedState => _expected is { } expected && clock.GetUtcNow() < expected.Until ? expected.State : State;

    /// <summary>When it last started playing. The last one to do so is in charge.</summary>
    public DateTimeOffset StartedPlayingAt { get; private set; }

    /// <summary>Call it after sending an order to toggle.</summary>
    public void OnToggleSent() => _expected =
        (ExpectedState == PlaybackState.Playing ? PlaybackState.Paused : PlaybackState.Playing, clock.GetUtcNow() + ConfirmationTime);

    /// <summary>Applies one message. Returns true if something visible changed.</summary>
    public bool Apply(string message)
    {
        var (key, value) = WnpProtocol.Parse(message);
        switch (key)
        {
            case "PLAYER":
                Name = Text(value) ?? "";
                return true;
            case "TITLE":
                Title = Text(value);
                return true;
            case "ARTIST":
                Artist = Text(value);
                return true;
            case "ALBUM":
                Album = Text(value);
                return true;
            case "COVER":
                CoverUrl = value.Length is > 0 and <= 2000 ? value : null;
                return true;
            case "STATE":
                SetState(value);
                return true;
            case "DURATION":
                _duration = WnpProtocol.ParseTime(value) is > 0 and var duration ? duration : null;
                return true;
            case "POSITION":
                _position = WnpProtocol.ParseTime(value);
                _positionAt = clock.GetUtcNow();
                return true;
            case "VOLUME":
                Volume = Number(value) is { } volume ? Math.Clamp(volume, 0, 100) : Volume;
                return true;
            case "RATING":
                Liked = Number(value) is { } rating ? rating >= 3 : Liked;
                return true;
            case "REPEAT":
                Repeat = value switch { "ONE" => RepeatMode.One, "ALL" => RepeatMode.All, _ => RepeatMode.None };
                return true;
            case "SHUFFLE":
                Shuffle = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
                return true;
            default:
                return false;
        }
    }

    public MediaSnapshot ToSnapshot(string? coverKey) => new()
    {
        Source = "bridge",
        AppName = Name.Length > 0 ? Name : null,
        Title = Title,
        Artist = Artist,
        Album = Album,
        CoverKey = coverKey,
        State = State,
        PositionSeconds = _duration is null ? null : _position,
        PositionAt = _positionAt,
        DurationSeconds = _duration,
        Volume = Volume,
        Shuffle = Shuffle,
        Repeat = Repeat,
        Liked = Liked,
        Can = FullCapabilities with
        {
            Seek = _duration is not null,
            Shuffle = Shuffle is not null,
            Repeat = Repeat is not null,
            Volume = Volume is not null,
            Like = Liked is not null,
        },
    };

    private void SetState(string value)
    {
        var state = value switch { "PLAYING" => PlaybackState.Playing, "PAUSED" => PlaybackState.Paused, _ => PlaybackState.Stopped };
        if (state == PlaybackState.Playing && State != PlaybackState.Playing)
        {
            StartedPlayingAt = clock.GetUtcNow();
        }
        State = state;
        _expected = null;
    }

    private static string? Text(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            return null;
        }
        return text.Length > WnpProtocol.MaxTextLength ? text[..WnpProtocol.MaxTextLength] : text;
    }

    private static int? Number(string value) =>
        double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? (int)Math.Round(Math.Clamp(number, -1000, 1000))
            : null;
}
