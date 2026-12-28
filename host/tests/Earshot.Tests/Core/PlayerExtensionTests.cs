using Earshot.Core.Setup;

namespace Earshot.Tests.Core;

public class PlayerExtensionTests
{
    private const string Config = """
        [Setting]
        check_spicetify_update = 1
        extensions = not-this-one.js

        [AdditionalOptions]
        custom_apps           = marketplace
        extensions            = webnowplaying.js| other.js |earshot.js
        sidebar_config        = 1
        """;

    [Fact]
    public void Reads_the_extensions_turned_on()
    {
        Assert.Equal(["webnowplaying.js", "other.js", "earshot.js"], PlayerExtension.Enabled(Config));
        Assert.True(PlayerExtension.IsEnabled(Config));
        Assert.True(PlayerExtension.IsEnabled(Config, PlayerExtension.StockBridge));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[AdditionalOptions]\nextensions =\n")]
    [InlineData("[AdditionalOptions]\nextensions = other.js\n")]
    [InlineData("[Setting]\nextensions = earshot.js\n")]
    public void Without_the_line_in_its_section_nothing_is_on(string config) => Assert.False(PlayerExtension.IsEnabled(config));

    [Fact]
    public void Lines_of_windows_and_names_in_capitals_count()
    {
        Assert.True(PlayerExtension.IsEnabled("[additionaloptions]\r\nEXTENSIONS = Earshot.JS\r\n"));
    }

    [Fact]
    public void The_last_line_of_a_command_comes_without_colors()
    {
        Assert.Equal("error Cannot find the player", PlayerExtension.LastLine("\u001b[32mok\u001b[0m Done\n\u001b[31merror\u001b[0m Cannot find the player\r\n\n"));
        Assert.Equal("", PlayerExtension.LastLine(""));
    }
}
