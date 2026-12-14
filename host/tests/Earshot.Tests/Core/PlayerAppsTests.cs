using Earshot.Core.Media;

namespace Earshot.Tests.Core;

public class PlayerAppsTests
{
    private static readonly PlayerApp Desktop = new("Player.exe", "Player", @"C:\Users\me\AppData\Roaming\Player\Player.exe");
    private static readonly PlayerApp Store = new("Company.Player_1a2b3c!App", "Player", null);

    /// <summary>Apps built on Chromium have ids that say nothing of where they are: the host finds their exe by their sound.</summary>
    private static readonly PlayerApp Chromium = new("Chromium.ABCDEF123", "Other player", @"C:\Program Files\Other\Other.exe");

    [Fact]
    public void The_last_one_to_play_goes_first_and_only_a_few_are_kept()
    {
        var list = PlayerApps.Add([], Desktop);
        list = PlayerApps.Add(list, Store);
        list = PlayerApps.Add(list, Chromium);
        list = PlayerApps.Add(list, Desktop with { Path = @"D:\Player\Player.exe" });
        Assert.Equal(["Player.exe", "Chromium.ABCDEF123", "Company.Player_1a2b3c!App"], list.Select(p => p.Id));
        Assert.Equal(@"D:\Player\Player.exe", list[0].Path);

        list = PlayerApps.Add(list, new PlayerApp("New.exe", "New", @"C:\New.exe"));
        Assert.Equal(PlayerApps.Max, list.Count);
        Assert.Equal(["New.exe", "Player.exe", "Chromium.ABCDEF123"], list.Select(p => p.Id));
    }

    [Fact]
    public void The_helper_apps_of_the_tests_are_told_apart()
    {
        Assert.True(PlayerApps.IsEarshot("Earshot.TestPlayer.exe"));
        Assert.False(PlayerApps.IsEarshot("Player.exe"));
    }

    [Theory]
    [InlineData("Player.exe", "Player")]
    [InlineData("Company.Player_1a2b3c!App", "Player")]
    [InlineData("Browser", "Browser")]
    public void Names_can_be_shown(string id, string name) => Assert.Equal(name, PlayerApps.FriendlyName(id));

    [Fact]
    public void Desktop_apps_start_from_their_exe_and_store_apps_by_their_id()
    {
        Assert.Equal((Desktop.Path!, (string?)null), PlayerApps.Launch(Desktop));
        Assert.Equal((Chromium.Path!, (string?)null), PlayerApps.Launch(Chromium));
        Assert.Equal(("explorer.exe", @"shell:AppsFolder\Company.Player_1a2b3c!App"), PlayerApps.Launch(Store));
    }

    [Theory]
    [InlineData("Player.exe", null)]
    [InlineData("Chromium.ABCDEF123", null)]
    [InlineData("Player.exe", "Player.exe")]
    [InlineData("Player.exe", @"C:\Windows\notes.txt")]
    [InlineData("App!x\" & calc", null)]
    [InlineData(@"App!x ..\..\x", null)]
    [InlineData("", null)]
    public void What_cannot_be_opened_safely_is_not_opened(string id, string? path) =>
        Assert.Null(PlayerApps.Launch(new PlayerApp(id, "App", path)));
}
