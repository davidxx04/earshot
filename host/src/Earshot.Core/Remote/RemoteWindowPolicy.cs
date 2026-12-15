namespace Earshot.Core.Remote;

/// <summary>
/// Windows the phone may never open, because with clicks and typing they run anything on the PC: the shell (its address bar
/// runs commands), consoles, editors with a console inside, system tools, remote desktops, and the panel of Earshot, which makes
/// pairing codes. The remote view is for a media app; whoever holds the phone should not get the whole PC from it.
/// </summary>
public static class RemoteWindowPolicy
{
    private static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        // The shell and system tools
        "explorer", "Taskmgr", "regedit", "mmc", "SystemSettings", "control", "SecHealthUI", "msconfig", "mstsc", "msiexec",
        "mshta", "rundll32",
        // Consoles
        "cmd", "powershell", "pwsh", "powershell_ise", "WindowsTerminal", "OpenConsole", "conhost", "wsl", "wslhost", "bash",
        "mintty", "alacritty", "wezterm-gui", "ConEmu", "ConEmu64",
        // Editors with a console inside
        "Code", "Cursor", "devenv", "idea64", "rider64", "pycharm64", "webstorm64", "clion64", "goland64", "studio64",
    };

    /// <param name="processName">Name of the program without ".exe", as Windows reports it.</param>
    /// <param name="title">Title of the window.</param>
    public static bool IsAllowed(string processName, string title) => !Blocked.Contains(processName) && !IsPanel(title);

    /// <summary>The panel in a window of its own ("Earshot") or in a tab ("Earshot - " and the name of the browser).</summary>
    private static bool IsPanel(string title) =>
        title == "Earshot" || title.StartsWith("Earshot -", StringComparison.Ordinal) || title.StartsWith("Earshot –", StringComparison.Ordinal)
        || title.StartsWith("Earshot —", StringComparison.Ordinal) || title.StartsWith("Earshot and ", StringComparison.Ordinal);
}
