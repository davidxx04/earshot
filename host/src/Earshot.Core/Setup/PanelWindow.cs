namespace Earshot.Core.Setup;

/// <summary>
/// The panel opens in a window of its own, without tabs or address bar, so it looks like the program it is. Browsers built on
/// Chromium do that with --app. The default browser is used when it can; otherwise another browser of the PC that can; otherwise
/// the panel opens in a tab, as any link.
/// </summary>
public static class PanelWindow
{
    public const int Width = 1200;
    public const int Height = 860;

    private static readonly HashSet<string> AppWindowBrowsers =
        new(["msedge.exe", "chrome.exe", "brave.exe", "vivaldi.exe", "chromium.exe"], StringComparer.OrdinalIgnoreCase);

    public static bool OpensAppWindows(string exe) => AppWindowBrowsers.Contains(Path.GetFileName(exe));

    /// <summary>The browser to open the window with, or null to open a tab.</summary>
    public static string? Pick(string? defaultBrowser, IEnumerable<string> installed) =>
        defaultBrowser is not null && OpensAppWindows(defaultBrowser) ? defaultBrowser : installed.FirstOrDefault(OpensAppWindows);

    public static string[] Arguments(string url) => [$"--app={url}", $"--window-size={Width},{Height}"];
}
