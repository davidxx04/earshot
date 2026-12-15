using System.Net.Http.Headers;
using System.Text.Json;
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
        name = name.Length > 250 ? name[^250..] : name;
        if (options.AfterUpdate is { } previous)
        {
            WaitForExit(previous);
        }
        using var mutex = TakeMutex(name, options.AfterUpdate is not null, out var isFirst);
        if (!isFirst && options.AfterUpdate is not null)
        {
            return 3; // the old version is still there: it keeps working, and this one is not needed
        }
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
            if (options.AfterUpdate is not null)
            {
                _ = Task.Run(() => Updater.RemoveOld(host.System.Program.Target));
            }
            TrayApp.Run(host);
            return 0;
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException)
        {
            ConsoleOutput.WriteLine($"Earshot cannot start: {e.Message}");
            // A new version that does not start gives its place back to the one before.
            if (options.AfterUpdate is not null && Environment.ProcessPath is { } exe)
            {
                mutex.ReleaseMutex();
                Updater.RollBack(exe);
            }
            return 4;
        }
        finally
        {
            Task.Run(async () => await host.DisposeAsync()).GetAwaiter().GetResult();
        }
    }

    /// <summary>The version before closes itself right after starting this one. It may take some seconds to restore the output.</summary>
    private static void WaitForExit(int processId)
    {
        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(processId);
            previous.WaitForExit(TimeSpan.FromSeconds(60));
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    private static Mutex TakeMutex(string name, bool patient, out bool isFirst)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(patient ? 30 : 0);
        while (true)
        {
            var mutex = new Mutex(true, name, out isFirst);
            if (isFirst || DateTime.UtcNow >= deadline)
            {
                return mutex;
            }
            mutex.Dispose();
            Thread.Sleep(500);
        }
    }

    /// <summary>Opening Earshot again shows the panel of the one that is running, with a launch code that it asks it for.</summary>
    private static void OpenPanel(HostOptions options)
    {
        var paths = new AppPaths(options.DataDirectory);
        if (!File.Exists(paths.AdminToken))
        {
            return;
        }
        var port = options.AdminPort ?? new ConfigStore(paths.Config).Read(c => c.Ports.Admin);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", File.ReadAllText(paths.AdminToken).Trim());
            using var response = http.PostAsync("/api/launch/new", null).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            using var answer = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            new CommandRunner().OpenWindow($"http://127.0.0.1:{port}/#{answer.RootElement.GetProperty("code").GetString()}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            // The other one is still starting or closing: nothing to show.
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
