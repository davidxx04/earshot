using System.Globalization;

namespace Earshot.Core.Media;

/// <summary>Strings of the classic WebNowPlaying protocol, revision 1. See docs/PLAYER-BRIDGE.md.</summary>
public static class WnpProtocol
{
    public const string Handshake = "ADAPTER_VERSION 1.0.0;WNPRLIB_REVISION 1";
    public const string Toggle = "TOGGLE_PLAYING";
    public const int MaxMessageBytes = 8 * 1024;
    public const int MaxTextLength = 500;

    /// <summary>Splits "KEY the value" at the first space.</summary>
    public static (string Key, string Value) Parse(string message)
    {
        var space = message.IndexOf(' ');
        return space < 0 ? (message, "") : (message[..space], message[(space + 1)..]);
    }

    /// <summary>Reads "m:ss" or "h:mm:ss". Null if it is something else.</summary>
    public static double? ParseTime(string text)
    {
        var seconds = 0;
        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3)
        {
            return null;
        }
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > 100_000)
            {
                return null;
            }
            seconds = seconds * 60 + number;
        }
        return seconds;
    }

    /// <summary>The message for a command, or null if there is nothing to send.</summary>
    public static string? Format(MediaCommand command, MediaSnapshot current) => command.Type switch
    {
        // The protocol only has a toggle, so it is sent only when the state is not already the wanted one.
        MediaCommandType.Play => current.State == PlaybackState.Playing ? null : Toggle,
        MediaCommandType.Pause => current.State == PlaybackState.Playing ? Toggle : null,
        MediaCommandType.TogglePlayPause => Toggle,
        MediaCommandType.Next => "NEXT",
        MediaCommandType.Previous => "PREVIOUS",
        MediaCommandType.Seek => FormatSeek(command.Value ?? 0, current.DurationSeconds),
        MediaCommandType.SetVolume => $"SET_VOLUME {(int)Math.Round(command.Value ?? 0)}",
        MediaCommandType.ToggleShuffle => "TOGGLE_SHUFFLE",
        MediaCommandType.ToggleRepeat => "TOGGLE_REPEAT",
        MediaCommandType.ToggleLike => "TOGGLE_THUMBS_UP",
        _ => null,
    };

    private static string? FormatSeek(double seconds, double? duration)
    {
        if (duration is not > 0)
        {
            return null;
        }
        var fraction = Math.Clamp(seconds / duration.Value, 0, 1);
        return string.Create(CultureInfo.InvariantCulture, $"SET_POSITION {(int)seconds}:{fraction:0.#######}");
    }
}
