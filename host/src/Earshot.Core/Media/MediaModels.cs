namespace Earshot.Core.Media;

public enum PlaybackState
{
    Stopped,
    Paused,
    Playing,
}

public enum RepeatMode
{
    None,
    All,
    One,
}

/// <summary>What the current source lets the user do. The phone hides the rest.</summary>
public sealed record MediaCapabilities
{
    public bool PlayPause { get; init; }
    public bool Next { get; init; }
    public bool Previous { get; init; }
    public bool Seek { get; init; }
    public bool Shuffle { get; init; }
    public bool Repeat { get; init; }
    public bool Volume { get; init; }
    public bool Like { get; init; }

    /// <summary>The player can show its lists, search, and play, queue or like any song (see <see cref="LibraryProtocol"/>).</summary>
    public bool Library { get; init; }
}

/// <summary>What is playing, in a form that does not depend on where it came from.</summary>
public sealed record MediaSnapshot
{
    /// <summary>"bridge", "system", "fake" or "none".</summary>
    public string Source { get; init; } = "none";

    /// <summary>Name of the app, to show it to the user.</summary>
    public string? AppName { get; init; }

    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }

    /// <summary>Key of the cover in the cover endpoint. Changes when the image changes.</summary>
    public string? CoverKey { get; init; }

    public PlaybackState State { get; init; } = PlaybackState.Stopped;

    /// <summary>Position when <see cref="PositionAt"/> was taken. Null if the source has no timeline.</summary>
    public double? PositionSeconds { get; init; }

    public DateTimeOffset? PositionAt { get; init; }
    public double? DurationSeconds { get; init; }

    /// <summary>Volume of the player itself, 0 to 100.</summary>
    public int? Volume { get; init; }

    public bool? Shuffle { get; init; }
    public RepeatMode? Repeat { get; init; }
    public bool? Liked { get; init; }

    public MediaCapabilities Can { get; init; } = new();

    public static readonly MediaSnapshot Empty = new();
}

public enum MediaCommandType
{
    Play,
    Pause,
    TogglePlayPause,
    Next,
    Previous,
    Seek,
    SetVolume,
    ToggleShuffle,
    ToggleRepeat,
    ToggleLike,
}

/// <param name="Value">Seconds for Seek, 0 to 100 for SetVolume.</param>
public sealed record MediaCommand(MediaCommandType Type, double? Value = null)
{
    /// <summary>Names used by the HTTP API.</summary>
    private static readonly Dictionary<string, MediaCommandType> Names = new()
    {
        ["play"] = MediaCommandType.Play,
        ["pause"] = MediaCommandType.Pause,
        ["toggle"] = MediaCommandType.TogglePlayPause,
        ["next"] = MediaCommandType.Next,
        ["previous"] = MediaCommandType.Previous,
        ["seek"] = MediaCommandType.Seek,
        ["volume"] = MediaCommandType.SetVolume,
        ["shuffle"] = MediaCommandType.ToggleShuffle,
        ["repeat"] = MediaCommandType.ToggleRepeat,
        ["like"] = MediaCommandType.ToggleLike,
    };

    /// <summary>Builds a command from its API name, or returns null if the name or the value is wrong.</summary>
    public static MediaCommand? Parse(string name, double? value)
    {
        if (!Names.TryGetValue(name, out var type))
        {
            return null;
        }
        return type switch
        {
            MediaCommandType.Seek => value is >= 0 and < 1_000_000 ? new MediaCommand(type, value) : null,
            MediaCommandType.SetVolume => value is >= 0 and <= 100 ? new MediaCommand(type, value) : null,
            _ => new MediaCommand(type),
        };
    }
}

/// <summary>A media session the user can choose.</summary>
public sealed record MediaSessionInfo(string Id, string Name, bool Selected);

public sealed record CoverImage(byte[] Data, string ContentType);

/// <summary>Something that knows what is playing and can control it.</summary>
public interface IMediaController
{
    /// <summary>True if there is something to show or control.</summary>
    bool IsAvailable { get; }

    MediaSnapshot Current { get; }

    /// <summary>Raised when <see cref="Current"/> or <see cref="IsAvailable"/> changes.</summary>
    event Action? Changed;

    Task ExecuteAsync(MediaCommand command);
}
