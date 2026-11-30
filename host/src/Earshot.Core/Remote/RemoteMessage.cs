using System.Text.Json;

namespace Earshot.Core.Remote;

/// <summary>A message of the phone in the remote view. Which fields matter depends on the type.</summary>
public sealed record RemoteMessage
{
    public const int MaxTextLength = 1000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Type { get; init; } = "";

    // start
    public string? Window { get; init; }
    public bool Jpeg { get; init; }

    // start, quality: "max", "high" or "saver". Versions of the app before it only said whether the network was metered.
    public string? Quality { get; init; }
    public bool Metered { get; init; }

    /// <summary>The quality asked for, or the one that corresponds to the network for older versions of the app.</summary>
    public VideoQuality VideoQuality => VideoProfile.ParseQuality(Quality) ?? (Metered ? VideoQuality.Saver : VideoQuality.High);

    // tap, doubleTap, longPress, scroll: 0 to 1 over the client area
    public double X { get; init; } = double.NaN;
    public double Y { get; init; } = double.NaN;

    // scroll: how much the finger moved, as a fraction of the width and height of the window
    public double Dx { get; init; }
    public double Dy { get; init; }

    // text, key
    public string? Text { get; init; }
    public string? Key { get; init; }

    // ack
    public uint Seq { get; init; }

    /// <summary>Null if it cannot be understood.</summary>
    public static RemoteMessage? Parse(string json)
    {
        try
        {
            var message = JsonSerializer.Deserialize<RemoteMessage>(json, Json);
            return message is { Type.Length: > 0 } && (message.Text?.Length ?? 0) <= MaxTextLength ? message : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
