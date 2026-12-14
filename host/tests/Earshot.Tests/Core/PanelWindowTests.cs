using Earshot.Core.Setup;

namespace Earshot.Tests.Core;

public class PanelWindowTests
{
    private const string Edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Firefox = @"C:\Program Files\Mozilla Firefox\firefox.exe";

    [Fact]
    public void The_default_browser_opens_it_when_it_can()
    {
        Assert.Equal(Chrome, PanelWindow.Pick(Chrome, [Edge, Chrome]));
    }

    [Fact]
    public void Another_browser_opens_it_when_the_default_one_cannot()
    {
        Assert.Equal(Edge, PanelWindow.Pick(Firefox, [Firefox, Edge]));
        Assert.Equal(Edge, PanelWindow.Pick(null, [Edge]));
    }

    [Fact]
    public void Without_such_a_browser_it_opens_in_a_tab()
    {
        Assert.Null(PanelWindow.Pick(Firefox, [Firefox]));
        Assert.Null(PanelWindow.Pick(null, []));
    }

    [Fact]
    public void The_window_has_the_address_of_the_panel_and_a_size()
    {
        Assert.Equal(["--app=http://127.0.0.1:47822/#token&phone", "--window-size=1200,860"], PanelWindow.Arguments("http://127.0.0.1:47822/#token&phone"));
    }
}
