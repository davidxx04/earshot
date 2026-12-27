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
    public const string Title = "Earshot";

    /// <summary>What the taskbar knows the window by, so it is Earshot there and not one more window of the browser.</summary>
    public const string AppId = "Earshot.Panel";

    private static readonly HashSet<string> AppWindowBrowsers =
        new(["msedge.exe", "chrome.exe", "brave.exe", "vivaldi.exe", "chromium.exe"], StringComparer.OrdinalIgnoreCase);

    public static bool OpensAppWindows(string exe) => AppWindowBrowsers.Contains(Path.GetFileName(exe));

    /// <summary>The browser to open the window with, or null to open a tab.</summary>
    public static string? Pick(string? defaultBrowser, IEnumerable<string> installed) =>
        defaultBrowser is not null && OpensAppWindows(defaultBrowser) ? defaultBrowser : installed.FirstOrDefault(OpensAppWindows);

    public static string[] Arguments(string url) => [$"--app={url}", $"--window-size={Width},{Height}"];

    /// <summary>
    /// If a window is the panel as the browser opened it. Browsers name the windows of --app after the address (like Chrome.127.0.0.1_/), so
    /// a normal window that shows a page called Earshot is not it.
    /// </summary>
    public static bool IsUnmarked(string title, string? appId) => title == Title && appId?.Contains("127.0.0.1") == true;
}
