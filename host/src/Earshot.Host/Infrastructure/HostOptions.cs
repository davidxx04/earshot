namespace Earshot.Host.Infrastructure;

/// <summary>Command line options. Run <c>Earshot.exe --help</c> to see them.</summary>
public sealed record HostOptions
{
    public const string Help = """
        Earshot.exe [command] [options]

        Commands
          (none)                Start the host with its tray icon
          mcp                   Start an MCP server on stdin/stdout that talks to the running host
          setup --dry-run       List what "Install everything" would do, without changing anything

        Options
          --data-dir <path>     Where config and logs live (default: %APPDATA%\Earshot)
          --public-port <n>     Port the phone app is served on
          --admin-port <n>      Port of the settings panel (loopback only)
          --bridge-port <n>     Port of the player bridge (loopback only), 0 disables it
          --test-source <name>  Use a synthetic audio source: sine or silence
          --media fake          Use a fake player instead of the real ones
          --safe                Never change anything on the system: no output switching, power requests,
                                autostart, Tailscale or installers. Implies --media fake, and disables the
                                bridge unless --bridge-port is given
          --remote-only <name>  The remote view only sees the windows of this process. In safe mode it sees
                                none without this option
          --no-tray             Do not show the tray icon
          --no-browser          Do not open the settings panel on the first start
          --after-update <pid>  Used by the updater: wait for the old version, process <pid>, to end
        """;

    public string Command { get; init; } = "run";
    public string? DataDirectory { get; init; }
    public int? PublicPort { get; init; }
    public int? AdminPort { get; init; }
    public int? BridgePort { get; init; }
    public string? TestSource { get; init; }
    public bool FakeMedia { get; init; }
    public bool Safe { get; init; }
    public string? RemoteOnly { get; init; }
    public bool NoTray { get; init; }
    public bool NoBrowser { get; init; }
    public bool DryRun { get; init; }

    /// <summary>Started by the updater of the version before, whose process id this is: wait for it to end.</summary>
    public int? AfterUpdate { get; init; }

    public static HostOptions Parse(IReadOnlyList<string> args)
    {
        var options = new HostOptions();
        for (var i = 0; i < args.Count; i++)
        {
            string Next() => ++i < args.Count ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value");
            int Port() => int.TryParse(Next(), out var port) && port is >= 0 and <= 65535
                ? port
                : throw new ArgumentException($"{args[i - 1]} needs a port number");

            options = args[i] switch
            {
                "mcp" or "setup" when i == 0 => options with { Command = args[i] },
                "--help" or "-h" or "/?" => options with { Command = "help" },
                "--data-dir" => options with { DataDirectory = Path.GetFullPath(Next()) },
                "--public-port" => options with { PublicPort = Port() },
                "--admin-port" => options with { AdminPort = Port() },
                "--bridge-port" => options with { BridgePort = Port() },
                "--test-source" => options with { TestSource = Next() },
                "--media" => options with { FakeMedia = Next() == "fake" },
                "--remote-only" => options with { RemoteOnly = Next() },
                "--safe" => options with { Safe = true },
                "--no-tray" => options with { NoTray = true },
                "--no-browser" => options with { NoBrowser = true },
                "--dry-run" => options with { DryRun = true },
                "--after-update" => options with
                {
                    AfterUpdate = int.TryParse(Next(), out var pid) && pid > 0 ? pid : throw new ArgumentException("--after-update needs a process id"),
                },
                var unknown => throw new ArgumentException($"Unknown option: {unknown}"),
            };
        }
        return options.Safe ? options with { FakeMedia = true, BridgePort = options.BridgePort ?? 0 } : options;
    }
}
