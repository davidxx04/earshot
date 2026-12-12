using System.Text.Json;
using System.Text.Json.Nodes;

namespace Earshot.Core.Media;

/// <summary>A list of songs the user keeps in the player: a playlist, or the songs they liked.</summary>
/// <param name="Editable">Songs can be added to it: the user made it, or it is shared with them. Null if the player does not say.</param>
public sealed record LibraryList(string Id, string Name, string? ImageUrl, int? Count, bool? Editable = null);

public sealed record LibraryTrack(string Id, string Title, string? Artist, string? Album, string? ImageUrl, double? DurationSeconds, bool? Liked);

/// <summary>Part of the songs of a list, or the results of a search.</summary>
public sealed record LibraryPage(string? Name, string? ImageUrl, int? Total, IReadOnlyList<LibraryTrack> Items);

public enum LibraryFailure
{
    /// <summary>No connected player can answer.</summary>
    Unavailable,

    /// <summary>The player did not answer in time.</summary>
    Timeout,

    /// <summary>The player answered with an error.</summary>
    Refused,
}

public sealed class LibraryException(LibraryFailure failure, string message) : Exception(message)
{
    public LibraryFailure Failure => failure;
}

/// <summary>
/// Earshot's extension of the bridge protocol, so that the phone can browse the player: its lists, a search, and playing,
/// queueing or liking a song. Requests and answers are JSON. See docs/PLAYER-BRIDGE.md.
/// </summary>
public static class LibraryProtocol
{
    /// <summary>Player → Earshot, "LIBRARY 1": it can answer requests of this revision.</summary>
    public const string Announce = "LIBRARY";

    /// <summary>Earshot → player: one request.</summary>
    public const string Ask = "LIBRARY_ASK";

    /// <summary>Player → Earshot: the answer to one request.</summary>
    public const string Result = "LIBRARY_RESULT";

    public const string Revision = "1";

    public const string Lists = "lists";
    public const string Tracks = "tracks";
    public const string Search = "search";
    public const string Play = "play";
    public const string Queue = "queue";
    public const string Like = "like";

    /// <summary>The song that the player has now, as a song of a list, so that the phone can queue it or add it to a list.</summary>
    public const string Now = "now";

    /// <summary>Adds a song at the end of a list.</summary>
    public const string Add = "add";

    /// <summary>A page of a long list is the biggest message, far below this.</summary>
    public const int MaxResultBytes = 1024 * 1024;

    public const int MaxItems = 500;
    public const int MaxPageSize = 100;
    public const int MaxQueryLength = 200;
    private const int MaxIdLength = 300;
    private const int MaxTextLength = 300;
    private const int MaxUrlLength = 2000;

    /// <summary>The ids come from the player and go back to it untouched. Only their size and characters are checked.</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: > 0 and <= MaxIdLength } && !id.Any(char.IsControl);

    public static string FormatAsk(string id, string op, JsonObject? args = null)
    {
        var request = new JsonObject { ["id"] = id, ["op"] = op };
        foreach (var (name, value) in args ?? [])
        {
            request[name] = value?.DeepClone();
        }
        return $"{Ask} {request.ToJsonString()}";
    }

    /// <summary>Reads the value of a <see cref="Result"/> message: the id of the request and the body of the answer.</summary>
    public static bool TryParseResult(string value, out string id, out JsonElement body)
    {
        id = "";
        body = default;
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }
            id = idElement.GetString()!;
            body = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The error the player gave instead of an answer, or null.</summary>
    public static string? ErrorOf(JsonElement body) =>
        body.TryGetProperty("error", out var error) ? Text(error) ?? "The player refused" : null;

    public static IReadOnlyList<LibraryList> ReadLists(JsonElement body)
    {
        var lists = new List<LibraryList>();
        foreach (var item in Items(body))
        {
            if (Id(item) is { } id && Text(item, "name") is { } name)
            {
                lists.Add(new LibraryList(id, name, Url(item, "image"), Count(item, "count"), Bool(item, "editable")));
            }
        }
        return lists;
    }

    public static LibraryPage ReadPage(JsonElement body)
    {
        var tracks = new List<LibraryTrack>();
        foreach (var item in Items(body))
        {
            if (ReadTrack(item) is { } track)
            {
                tracks.Add(track);
            }
        }
        return new LibraryPage(Text(body, "name"), Url(body, "image"), Count(body, "total"), tracks);
    }

    /// <summary>The answer to <see cref="Now"/>: the song in "item", or nothing.</summary>
    public static LibraryTrack? ReadNow(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("item", out var item) ? ReadTrack(item) : null;

    private static LibraryTrack? ReadTrack(JsonElement item) =>
        Id(item) is { } id && Text(item, "title") is { } title
            ? new LibraryTrack(id, title, Text(item, "artist"), Text(item, "album"), Url(item, "image"), Seconds(item, "duration"), Bool(item, "liked"))
            : null;

    public static bool? ReadLiked(JsonElement body) => Bool(body, "liked");

    private static IEnumerable<JsonElement> Items(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Take(MaxItems)
            : [];

    private static string? Id(JsonElement item) => Text(item, "id", MaxIdLength) is { } id && IsValidId(id) ? id : null;

    private static string? Text(JsonElement item, string name, int max = MaxTextLength) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? Text(value, max) : null;

    private static string? Text(JsonElement value, int max = MaxTextLength)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        var text = value.GetString()!.Trim();
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }

    private static string? Url(JsonElement item, string name) =>
        Text(item, name, MaxUrlLength) is { } url && CoverPolicy.IsUrlAllowed(url, out _) ? url : null;

    private static int? Count(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) && count >= 0
            ? count
            : null;

    private static double? Seconds(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.GetDouble() is > 0 and < 1_000_000 and var seconds
            ? seconds
            : null;

    private static bool? Bool(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
            ? value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;
}
