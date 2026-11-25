using Earshot.Core.Config;
using Earshot.Core.Setup;
using Earshot.Host.Infrastructure;
using Earshot.Host.Mcp;
using Earshot.Host.Setup;
using Earshot.Host.Tray;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Host;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        HostOptions options;
        try
        {
            options = HostOptions.Parse(args);
        }
        catch (ArgumentException e)
        {
            ConsoleOutput.WriteLine(e.Message);
            ConsoleOutput.WriteLine(HostOptions.Help);
            return 2;
        }

        switch (options.Command)
        {
            case "help":
                ConsoleOutput.WriteLine(HostOptions.Help);
                return 0;
            case "mcp":
                Task.Run(() => McpCommand.RunAsync(options)).GetAwaiter().GetResult();
                return 0;
            case "setup":
                return SetupCommand(options).GetAwaiter().GetResult();
            default:
                return Run(options);
        }
    }

    private static int Run(HostOptions options)
    {
        // One host per data folder.
        var name = $"Earshot-{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(new AppPaths(options.DataDirectory).Data.ToLowerInvariant()))}";
        using var mutex = new Mutex(true, name.Length > 250 ? name[^250..] : name, out var isFirst);
        if (!isFirst)
        {
            ConsoleOutput.WriteLine("Earshot is already running.");
            if (!options.NoBrowser)
            {
                OpenPanel(options);
            }
            return 3;
        }

        // The web servers live on background threads. This thread belongs to the tray icon.
        var host = new HostApp(options);
        try
        {
            Task.Run(host.StartAsync).GetAwaiter().GetResult();
            TrayApp.Run(host);
            return 0;
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
        {
            ConsoleOutput.WriteLine($"Earshot cannot start: {e.Message}");
            return 4;
        }
        finally
        {
            Task.Run(async () => await host.DisposeAsync()).GetAwaiter().GetResult();
        }
    }

    /// <summary>Opening Earshot again shows the panel of the one that is running.</summary>
    private static void OpenPanel(HostOptions options)
    {
        var paths = new AppPaths(options.DataDirectory);
        if (File.Exists(paths.AdminToken))
        {
            var port = options.AdminPort ?? new ConfigStore(paths.Config).Read(c => c.Ports.Admin);
            new CommandRunner().Open($"http://127.0.0.1:{port}/#{File.ReadAllText(paths.AdminToken).Trim()}");
        }
    }

    private static async Task<int> SetupCommand(HostOptions options)
    {
        if (!options.DryRun)
        {
            ConsoleOutput.WriteLine("Only \"setup --dry-run\" is available here. Open the settings panel to install.");
            return 2;
        }
        var setup = new SetupRunner(SetupSteps.Create(SetupContext.ForDryRun(options, NullLoggerFactory.Instance)));
        foreach (var line in await setup.DryRunAsync())
        {
            ConsoleOutput.WriteLine(line);
        }
        return 0;
    }
}
