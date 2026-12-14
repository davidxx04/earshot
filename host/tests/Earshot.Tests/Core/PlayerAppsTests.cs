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

    [Fact]
    public void An_app_with_two_ids_is_offered_once()
    {
        var other = Chromium with { Id = "Other.exe" };
        var list = PlayerApps.Add([Chromium, Store], other);
        Assert.Equal(["Other.exe", "Company.Player_1a2b3c!App"], list.Select(p => p.Id));

        // Store apps have no exe of their own on the list, and are told apart by their id.
        list = PlayerApps.Unique([Store, Store with { Id = "Company.Other_1a2b3c!App" }, Chromium, Chromium with { Path = Chromium.Path!.ToUpperInvariant() }]);
        Assert.Equal(["Company.Player_1a2b3c!App", "Company.Other_1a2b3c!App", "Chromium.ABCDEF123"], list.Select(p => p.Id));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Only_programs_with_windows_are_offered(ushort subsystem, bool windowed) =>
        Assert.Equal(windowed, PlayerApps.IsWindowedExe(Exe(subsystem)));

    [Fact]
    public void Files_that_are_not_programs_are_not_offered()
    {
        Assert.False(PlayerApps.IsWindowedExe([]));
        Assert.False(PlayerApps.IsWindowedExe(new byte[512]));

        var noSignature = Exe(2);
        noSignature[0x80] = (byte)'X';
        Assert.False(PlayerApps.IsWindowedExe(noSignature));

        var headerOutside = Exe(2);
        headerOutside[0x3C] = 0xF0;
        headerOutside[0x3D] = 0xFF;
        Assert.False(PlayerApps.IsWindowedExe(headerOutside));

        var negative = Exe(2);
        negative[0x3F] = 0x80;
        Assert.False(PlayerApps.IsWindowedExe(negative));
    }

    [Theory]
    [InlineData(@"""C:\Program Files\Browser\browser.exe"" --single-argument %1", @"C:\Program Files\Browser\browser.exe")]
    [InlineData(@"C:\Program Files\Old Browser\old.exe", @"C:\Program Files\Old Browser\old.exe")]
    [InlineData(@"  C:\Browser\b.EXE -url", @"C:\Browser\b.EXE")]
    [InlineData("\"", null)]
    [InlineData("browser", null)]
    public void The_exe_of_a_command_is_found(string command, string? exe) => Assert.Equal(exe, PlayerApps.ExeOfCommand(command));

    [Fact]
    public void Browsers_are_not_offered()
    {
        string[] browsers = [@"""C:\Program Files\Browser\browser.exe"" %1", @"C:\Program Files\Old Browser\old.exe"];
        Assert.True(PlayerApps.IsBrowser(@"c:\program files\browser\BROWSER.exe", browsers));
        Assert.True(PlayerApps.IsBrowser(@"C:\Program Files\Old Browser\old.exe", browsers));
        Assert.False(PlayerApps.IsBrowser(Chromium.Path!, browsers));
        Assert.False(PlayerApps.IsBrowser(Chromium.Path!, []));
    }

    /// <summary>The start of an exe: "MZ", where its PE header is, the signature and the subsystem.</summary>
    private static byte[] Exe(ushort subsystem)
    {
        var bytes = new byte[0x200];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        bytes[0x3C] = 0x80;
        "PE\0\0"u8.CopyTo(bytes.AsSpan(0x80));
        BitConverter.TryWriteBytes(bytes.AsSpan(0x80 + 4 + 20 + 68), subsystem);
        return bytes;
    }
}
