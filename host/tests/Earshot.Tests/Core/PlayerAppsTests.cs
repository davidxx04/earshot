using Earshot.Core.Media;

namespace Earshot.Tests.Core;

public class PlayerAppsTests
{
    private static readonly PlayerApp Desktop = new("Player.exe", "Player", @"C:\Users\me\AppData\Roaming\Player\Player.exe");
    private static readonly PlayerApp Store = new("Company.Player_1a2b3c!App", "Player", null);
    private static readonly PlayerApp Shortcut = new("Browser", "Browser", null);

    [Fact]
    public void The_last_one_to_play_goes_first_and_only_a_few_are_kept()
    {
        var list = PlayerApps.Add([], Desktop);
        list = PlayerApps.Add(list, Store);
        list = PlayerApps.Add(list, Shortcut);
        list = PlayerApps.Add(list, Desktop with { Path = @"D:\Player\Player.exe" });
        Assert.Equal(["Player.exe", "Browser", "Company.Player_1a2b3c!App"], list.Select(p => p.Id));
        Assert.Equal(@"D:\Player\Player.exe", list[0].Path);

        list = PlayerApps.Add(list, new PlayerApp("Other.exe", "Other", @"C:\Other.exe"));
        Assert.Equal(PlayerApps.Max, list.Count);
        Assert.Equal(["Other.exe", "Player.exe", "Browser"], list.Select(p => p.Id));
    }

    [Theory]
    [InlineData("Player.exe", "Player")]
    [InlineData("Company.Player_1a2b3c!App", "Player")]
    [InlineData("Browser", "Browser")]
    public void Names_can_be_shown(string id, string name) => Assert.Equal(name, PlayerApps.FriendlyName(id));

    [Fact]
    public void Desktop_apps_start_from_their_exe_and_the_rest_through_the_start_menu()
    {
        Assert.Equal((Desktop.Path!, (string?)null), PlayerApps.Launch(Desktop));
        Assert.Equal(("explorer.exe", @"shell:AppsFolder\Company.Player_1a2b3c!App"), PlayerApps.Launch(Store));
        Assert.Equal(("explorer.exe", @"shell:AppsFolder\Browser"), PlayerApps.Launch(Shortcut));
    }

    [Theory]
    [InlineData("Player.exe", null)]
    [InlineData("Player.exe", "Player.exe")]
    [InlineData("Player.exe", @"C:\Windows\notes.txt")]
    [InlineData("App\" & calc", null)]
    [InlineData("App ..\\..\\x", null)]
    [InlineData("", null)]
    public void What_cannot_be_opened_safely_is_not_opened(string id, string? path) =>
        Assert.Null(PlayerApps.Launch(new PlayerApp(id, "App", path)));
}
