using System.Text.Json;
using System.Text.Json.Nodes;
using Earshot.Core.Media;

namespace Earshot.Tests.Core;

public class LibraryProtocolTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void A_request_is_one_line_of_json()
    {
        var message = LibraryProtocol.FormatAsk("7", "tracks", new JsonObject { ["list"] = "list:1", ["offset"] = 100 });
        Assert.StartsWith("LIBRARY_ASK {", message);
        var (key, value) = WnpProtocol.Parse(message);
        Assert.Equal(LibraryProtocol.Ask, key);
        var request = Json(value);
        Assert.Equal("7", request.GetProperty("id").GetString());
        Assert.Equal("tracks", request.GetProperty("op").GetString());
        Assert.Equal("list:1", request.GetProperty("list").GetString());
        Assert.Equal(100, request.GetProperty("offset").GetInt32());
    }

    [Fact]
    public void Reads_an_answer()
    {
        Assert.True(LibraryProtocol.TryParseResult("""{"id":"7","items":[]}""", out var id, out var body));
        Assert.Equal("7", id);
        Assert.Null(LibraryProtocol.ErrorOf(body));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"id":7}""")]
    [InlineData("""{"items":[]}""")]
    public void Ignores_broken_answers(string value) => Assert.False(LibraryProtocol.TryParseResult(value, out _, out _));

    [Fact]
    public void Reads_an_error()
    {
        Assert.Equal("Not now", LibraryProtocol.ErrorOf(Json("""{"id":"1","error":"Not now"}""")));
        Assert.Equal("The player refused", LibraryProtocol.ErrorOf(Json("""{"id":"1","error":5}""")));
    }

    [Fact]
    public void Reads_lists_and_drops_the_ones_without_id_or_name()
    {
        var lists = LibraryProtocol.ReadLists(Json("""
            {"items":[
              {"id":"list:1","name":"Road Trip","image":"https://img.example/1.jpg","count":12,"editable":true},
              {"id":"list:2","name":"  "},
              {"name":"No id"},
              {"id":"list:3","name":"Plain","image":"file:///c:/secret.png","count":-4},
              "nonsense"
            ]}
            """));
        Assert.Equal(2, lists.Count);
        Assert.Equal(new LibraryList("list:1", "Road Trip", "https://img.example/1.jpg", 12, true), lists[0]);
        Assert.Equal(new LibraryList("list:3", "Plain", null, null), lists[1]);
    }

    [Fact]
    public void Reads_a_page_of_songs()
    {
        var page = LibraryProtocol.ReadPage(Json("""
            {"name":"Road Trip","total":250,"items":[
              {"id":"track:1","title":"Night Train Home","artist":"The Quiet Platforms","album":"Last Departure","duration":200.5,"liked":true},
              {"id":"track:2","title":"No extras"},
              {"id":"track:3"}
            ]}
            """));
        Assert.Equal("Road Trip", page.Name);
        Assert.Equal(250, page.Total);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(new LibraryTrack("track:1", "Night Train Home", "The Quiet Platforms", "Last Departure", null, 200.5, true), page.Items[0]);
        Assert.Equal(new LibraryTrack("track:2", "No extras", null, null, null, null, null), page.Items[1]);
    }

    [Fact]
    public void Reads_the_song_that_sounds_now()
    {
        Assert.Equal(
            new LibraryTrack("track:1", "Night Train Home", null, null, null, null, false),
            LibraryProtocol.ReadNow(Json("""{"item":{"id":"track:1","title":"Night Train Home","liked":false}}""")));
        Assert.Null(LibraryProtocol.ReadNow(Json("""{"item":null}""")));
        Assert.Null(LibraryProtocol.ReadNow(Json("{}")));
    }

    [Fact]
    public void Long_texts_are_cut_and_long_lists_are_limited()
    {
        var items = new JsonArray();
        for (var i = 0; i < LibraryProtocol.MaxItems + 50; i++)
        {
            items.Add(new JsonObject { ["id"] = $"t{i}", ["title"] = new string('x', 1000) });
        }
        var page = LibraryProtocol.ReadPage(Json(new JsonObject { ["items"] = items }.ToJsonString()));
        Assert.Equal(LibraryProtocol.MaxItems, page.Items.Count);
        Assert.Equal(300, page.Items[0].Title.Length);
    }

    [Theory]
    [InlineData("list:1", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a\nb", false)]
    public void Checks_ids(string? id, bool valid) => Assert.Equal(valid, LibraryProtocol.IsValidId(id));

    [Fact]
    public void Ids_longer_than_300_are_refused() => Assert.False(LibraryProtocol.IsValidId(new string('a', 301)));
}
