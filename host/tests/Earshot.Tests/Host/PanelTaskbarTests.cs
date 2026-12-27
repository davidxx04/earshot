using System.Windows.Forms;
using Earshot.Core.Setup;
using Earshot.Host.Infrastructure;

namespace Earshot.Tests.Host;

public class PanelTaskbarTests
{
    [Fact]
    public void A_marked_window_is_Earshot_for_the_taskbar()
    {
        // Never shown: only its handle is needed.
        using var form = new Form();
        Assert.Null(PanelTaskbar.ReadAppId(form.Handle));

        PanelTaskbar.Mark(form.Handle, @"C:\Somewhere\Earshot.exe");

        Assert.Equal(PanelWindow.AppId, PanelTaskbar.ReadAppId(form.Handle));
        Assert.Equal(@"C:\Somewhere\Earshot.exe,0", PanelTaskbar.ReadIcon(form.Handle));
    }

    [Fact]
    public void A_window_that_is_gone_is_left_alone()
    {
        nint handle;
        using (var form = new Form())
        {
            handle = form.Handle;
        }
        PanelTaskbar.Mark(handle, @"C:\Somewhere\Earshot.exe");
        Assert.Null(PanelTaskbar.ReadAppId(handle));
    }
}
