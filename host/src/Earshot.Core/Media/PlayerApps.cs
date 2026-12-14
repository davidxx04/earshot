namespace Earshot.Core.Media;

/// <summary>A media app that has played on this PC, so the phone can open it again when it is closed.</summary>
/// <param name="Id">Its id in the Windows media controls (its AppUserModelId).</param>
/// <param name="Name">The name it gives itself.</param>
/// <param name="Path">Its exe. Null for apps from the Store, which are opened by their id.</param>
public sealed record PlayerApp(string Id, string Name, string? Path);

/// <summary>What the phone sees of a <see cref="PlayerApp"/>: where it lives on the PC is not its business.</summary>
public sealed record PlayerAppInfo(string Id, string Name);

/// <summary>
/// The media apps that have played here, most recent first. Nothing is searched or installed: Windows says which app plays, and
/// that is the one that can be opened again, whatever it is and however it was changed.
/// </summary>
public static class PlayerApps
{
    public const int Max = 3;

    /// <summary>The list with this app first.</summary>
    public static List<PlayerApp> Add(IEnumerable<PlayerApp> list, PlayerApp app) =>
        [app, .. list.Where(p => !string.Equals(p.Id, app.Id, StringComparison.OrdinalIgnoreCase)).Take(Max - 1)];

    /// <summary>"Player.exe" or "Company.App_hash!App" in a form that can be shown.</summary>
    public static string FriendlyName(string id)
    {
        var name = IsExeName(id) ? System.IO.Path.GetFileNameWithoutExtension(id) : id.Split('!')[0].Split('_')[0];
        return name.Split('.')[^1];
    }

    /// <summary>Windows knows some apps only by the name of their exe.</summary>
    public static bool IsExeName(string id) => id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The helper apps of Earshot's tests play too, on the same PC. They are never offered.</summary>
    public static bool IsEarshot(string id) => id.StartsWith("Earshot.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Apps from the Store: "Company.App_hash!App".</summary>
    public static bool IsPackaged(string id) => id.Contains('!');

    /// <summary>What to start to open the app: its exe, or Explorer with the id of a Store app. Null if it cannot be opened.</summary>
    public static (string File, string? Arguments)? Launch(PlayerApp app)
    {
        if (app.Path is { } path)
        {
            return System.IO.Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? (path, null) : null;
        }
        return IsPackaged(app.Id) && IsPlainId(app.Id) ? ("explorer.exe", $@"shell:AppsFolder\{app.Id}") : null;
    }

    /// <summary>Ids are letters, digits and a few signs. Anything else stays out of a command line.</summary>
    private static bool IsPlainId(string id) =>
        id.Length is > 0 and <= 200 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '!');
}
