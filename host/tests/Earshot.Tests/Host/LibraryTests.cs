using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Earshot.Core.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Earshot.Tests.Host;

public sealed class LibraryTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private FakeWnpPlayer _player = null!;
    private HttpClient _phone = null!;

    public async Task InitializeAsync()
    {
        _host = await TestHost.StartAsync(bridge: true);
        _player = await FakeWnpPlayer.ConnectAsync(_host.App.BridgePort!.Value, library: true);
        await TestHost.EventuallyAsync(() => _host.App.Media.Current.Can.Library, "library announced");
        _phone = _host.CreatePhone();
    }

    public async Task DisposeAsync()
    {
        _phone.Dispose();
        await _player.DisposeAsync();
        await _host.DisposeAsync();
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await _phone.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task The_phone_knows_that_the_player_has_a_library()
    {
        var state = await _host.ReadStateAsync();
        Assert.True(state.GetProperty("media").GetProperty("can").GetProperty("library").GetBoolean());
    }

    [Fact]
    public async Task Shows_the_lists_of_the_player()
    {
        var lists = (await GetJsonAsync("/api/library/lists")).GetProperty("items");
        Assert.Equal(["Liked songs", "Road Trip"], lists.EnumerateArray().Select(l => l.GetProperty("name").GetString()));
        Assert.Equal("list:1", lists[1].GetProperty("id").GetString());
        Assert.Equal(3, lists[1].GetProperty("count").GetInt32());
        Assert.True(lists[1].GetProperty("editable").GetBoolean());
        Assert.False(lists[0].GetProperty("editable").GetBoolean());
    }

    [Fact]
    public async Task Says_which_song_sounds_now()
    {
        var now = (await GetJsonAsync("/api/library/now")).GetProperty("item");
        Assert.Equal("track:1", now.GetProperty("id").GetString());
        Assert.Equal("Night Train Home", now.GetProperty("title").GetString());
        Assert.False(now.GetProperty("liked").GetBoolean());
    }

    [Fact]
    public async Task Adds_a_song_to_a_list()
    {
        var response = await _phone.PostAsJsonAsync("/api/library/add", new { list = "list:1", track = "track:2" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["list:1 track:2"], _player.Added);
    }

    [Fact]
    public async Task Shows_the_songs_of_a_list_page_by_page()
    {
        var page = await GetJsonAsync("/api/library/tracks?list=list%3A1&offset=0");
        Assert.Equal("Road Trip", page.GetProperty("name").GetString());
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        var first = page.GetProperty("items")[0];
        Assert.Equal("track:1", first.GetProperty("id").GetString());
        Assert.Equal("Night Train Home", first.GetProperty("title").GetString());
        Assert.Equal(200, first.GetProperty("duration").GetDouble());
        Assert.True(page.GetProperty("items")[1].GetProperty("liked").GetBoolean());

        var rest = await GetJsonAsync("/api/library/tracks?list=list%3A1&offset=2");
        Assert.Equal("Paper Lanterns", rest.GetProperty("items")[0].GetProperty("title").GetString());
        var ask = _player.LibraryAsks.Last();
        Assert.Equal(2, ask.GetProperty("offset").GetInt32());
        Assert.Equal(LibraryProtocol.MaxPageSize, ask.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task Searches_in_the_player()
    {
        var results = (await GetJsonAsync("/api/library/search?q=salt")).GetProperty("items");
        Assert.Equal("Salt on the Window", Assert.Single(results.EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal("salt", _player.LibraryAsks.Last().GetProperty("query").GetString());
    }

    [Fact]
    public async Task Plays_a_song_of_a_list()
    {
        var response = await _phone.PostAsJsonAsync("/api/library/play", new { list = "list:1", track = "track:3" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var ask = _player.LibraryAsks.Last();
        Assert.Equal("list:1", ask.GetProperty("list").GetString());
        Assert.Equal("track:3", ask.GetProperty("track").GetString());
        await TestHost.EventuallyAsync(() => _host.App.Media.Current is { Title: "Paper Lanterns", State: PlaybackState.Playing }, "playing");
    }

    [Fact]
    public async Task Plays_a_whole_list()
    {
        var response = await _phone.PostAsJsonAsync("/api/library/play", new { list = "list:1" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, _player.LibraryAsks.Last().GetProperty("track").ValueKind);
    }

    [Fact]
    public async Task Queues_a_song()
    {
        var response = await _phone.PostAsJsonAsync("/api/library/queue", new { track = "track:2" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["track:2"], _player.Queued);
    }

    [Fact]
    public async Task Likes_and_unlikes_a_song()
    {
        var response = await _phone.PostAsJsonAsync("/api/library/like", new { track = "track:1", liked = true });
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("liked").GetBoolean());
        Assert.Contains("track:1", _player.Liked);

        response = await _phone.PostAsJsonAsync("/api/library/like", new { track = "track:1", liked = false });
        Assert.False((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("liked").GetBoolean());
        Assert.DoesNotContain("track:1", _player.Liked);
    }

    [Fact]
    public async Task An_error_of_the_player_is_a_bad_gateway()
    {
        _player.RefusesLibrary = true;
        var response = await _phone.GetAsync("/api/library/lists");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("refused", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("/api/library/tracks")]
    [InlineData("/api/library/tracks?list=list%3A1&offset=-1")]
    [InlineData("/api/library/search")]
    [InlineData("/api/library/search?q=%20%20")]
    public async Task Wrong_requests_never_reach_the_player(string path)
    {
        var asked = _player.LibraryAsks.Count;
        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsJsonAsync("/api/library/play", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsJsonAsync("/api/library/like", new { track = "track:1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsJsonAsync("/api/library/queue", new { track = new string('a', 400) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsJsonAsync("/api/library/add", new { track = "track:1" })).StatusCode);
        Assert.Equal(asked, _player.LibraryAsks.Count);
    }

    [Fact]
    public async Task Only_paired_phones_can_use_it()
    {
        using var stranger = _host.CreateStranger();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/library/lists")).StatusCode);
        Assert.Empty(_player.LibraryAsks);
    }

    [Fact]
    public async Task Without_a_player_that_can_the_phone_is_told_so()
    {
        await _player.DisposeAsync();
        await TestHost.EventuallyAsync(() => !_host.App.Media.Current.Can.Library, "library gone");
        var response = await _phone.GetAsync("/api/library/lists");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        // A player without the extension does not offer it either.
        await using var plain = await FakeWnpPlayer.ConnectAsync(_host.App.BridgePort!.Value);
        await TestHost.EventuallyAsync(() => _host.App.Media.Current.Source == "bridge", "plain player");
        Assert.False(_host.App.Media.Current.Can.Library);
    }

    [Fact]
    public async Task Pictures_are_downloaded_by_the_pc_and_only_if_a_player_named_them()
    {
        byte[] image = [0x89, 0x50, 0x4E, 0x47, 4, 5, 6];
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/list.png", () => Results.Bytes(image, "image/png"));
        await server.StartAsync();
        _player.ListImage = $"{server.Urls.First()}/list.png";

        var key = (await GetJsonAsync("/api/library/lists")).GetProperty("items")[1].GetProperty("image").GetString();
        var response = await _phone.GetAsync($"/api/library/picture/{key}");
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(image, await response.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await _phone.GetAsync("/api/library/picture/0123456789abcdef0123")).StatusCode);
    }
}
