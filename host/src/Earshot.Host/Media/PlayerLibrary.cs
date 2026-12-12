using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Earshot.Core.Media;

namespace Earshot.Host.Media;

/// <summary>
/// What the phone can do with the library of the player: see its lists and their songs, search, and play, queue or like a song.
/// It asks the player through the bridge and gives the phone keys for the pictures instead of their addresses, so the phone
/// never goes to the internet and Earshot only downloads pictures that a player named.
/// </summary>
public sealed class PlayerLibrary(PlayerBridge? bridge, CoverCache pictures)
{
    private const int MaxKnownPictures = 5000;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _pictureUrls = [];
    private readonly Queue<string> _pictureOrder = new();

    public sealed record ListView(string Id, string Name, string? Image, int? Count, bool? Editable);

    public sealed record TrackView(string Id, string Title, string? Artist, string? Album, string? Image, double? Duration, bool? Liked);

    public sealed record PageView(string? Name, string? Image, int? Total, IReadOnlyList<TrackView> Items);

    public async Task<IReadOnlyList<ListView>> ListsAsync(CancellationToken cancel)
    {
        var body = await AskAsync(LibraryProtocol.Lists, null, cancel);
        return LibraryProtocol.ReadLists(body).Select(l => new ListView(l.Id, l.Name, PictureKey(l.ImageUrl), l.Count, l.Editable)).ToList();
    }

    public async Task<PageView> TracksAsync(string list, int offset, CancellationToken cancel)
    {
        var body = await AskAsync(LibraryProtocol.Tracks, new JsonObject
        {
            ["list"] = list,
            ["offset"] = offset,
            ["limit"] = LibraryProtocol.MaxPageSize,
        }, cancel);
        return ToView(LibraryProtocol.ReadPage(body));
    }

    public async Task<PageView> SearchAsync(string query, CancellationToken cancel)
    {
        var body = await AskAsync(LibraryProtocol.Search, new JsonObject { ["query"] = query, ["limit"] = 30 }, cancel);
        return ToView(LibraryProtocol.ReadPage(body));
    }

    /// <summary>Plays a whole list, a song inside a list, or one song alone.</summary>
    public Task PlayAsync(string? list, string? track, CancellationToken cancel) =>
        AskAsync(LibraryProtocol.Play, new JsonObject { ["list"] = list, ["track"] = track }, cancel);

    public Task QueueAsync(string track, CancellationToken cancel) =>
        AskAsync(LibraryProtocol.Queue, new JsonObject { ["track"] = track }, cancel);

    /// <summary>The song that sounds now, or null if the player has none.</summary>
    public async Task<TrackView?> NowAsync(CancellationToken cancel)
    {
        var body = await AskAsync(LibraryProtocol.Now, null, cancel);
        return LibraryProtocol.ReadNow(body) is { } track ? ToView(track) : null;
    }

    /// <summary>Adds a song at the end of a list.</summary>
    public Task AddAsync(string list, string track, CancellationToken cancel) =>
        AskAsync(LibraryProtocol.Add, new JsonObject { ["list"] = list, ["track"] = track }, cancel);

    /// <summary>Returns what the player says the song has now.</summary>
    public async Task<bool> LikeAsync(string track, bool liked, CancellationToken cancel)
    {
        var body = await AskAsync(LibraryProtocol.Like, new JsonObject { ["track"] = track, ["liked"] = liked }, cancel);
        return LibraryProtocol.ReadLiked(body) ?? liked;
    }

    /// <summary>The picture of a key given in an earlier answer, or null.</summary>
    public async Task<CoverImage?> PictureAsync(string key)
    {
        string? url;
        lock (_lock)
        {
            _pictureUrls.TryGetValue(key, out url);
        }
        return url is not null && await pictures.DownloadAsync(url) is { } stored ? pictures.Get(stored) : null;
    }

    private Task<System.Text.Json.JsonElement> AskAsync(string op, JsonObject? args, CancellationToken cancel) =>
        bridge?.AskLibraryAsync(op, args, cancel) ?? throw new LibraryException(LibraryFailure.Unavailable, "The player bridge is off");

    private PageView ToView(LibraryPage page) => new(
        page.Name,
        PictureKey(page.ImageUrl),
        page.Total,
        page.Items.Select(ToView).ToList());

    private TrackView ToView(LibraryTrack t) => new(t.Id, t.Title, t.Artist, t.Album, PictureKey(t.ImageUrl), t.DurationSeconds, t.Liked);

    private string? PictureKey(string? url)
    {
        if (url is null)
        {
            return null;
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)), 0, 10).ToLowerInvariant();
        lock (_lock)
        {
            if (_pictureUrls.TryAdd(key, url))
            {
                _pictureOrder.Enqueue(key);
                if (_pictureOrder.Count > MaxKnownPictures)
                {
                    _pictureUrls.Remove(_pictureOrder.Dequeue());
                }
            }
        }
        return key;
    }
}
