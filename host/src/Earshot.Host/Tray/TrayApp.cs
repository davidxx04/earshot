using Earshot.Host.Infrastructure;

namespace Earshot.Host.Tray;

/// <summary>Keeps the process alive. Placeholder until its milestone.</summary>
internal static class TrayApp
{
    public static void Run(HostApp host)
    {
        _ = host;
        System.Windows.Forms.Application.Run();
    }
}
