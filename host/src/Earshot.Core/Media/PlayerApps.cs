namespace Earshot.Core.Media;

/// <summary>A media app that has played on this PC, so the phone can open it again when it is closed.</summary>
/// <param name="Id">Its id in the Windows media controls (its AppUserModelId).</param>
/// <param name="Path">Its exe, for apps that Windows knows only by the name of their exe.</param>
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

    /// <summary>Windows knows some apps only by the name of their exe. Those are opened from their path.</summary>
    public static bool IsExeName(string id) => id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What to start to open the app: its exe, or Explorer with its id, which opens what the Start menu or the Store installed.
    /// Null if it cannot be opened.
    /// </summary>
    public static (string File, string? Arguments)? Launch(PlayerApp app)
    {
        if (IsExeName(app.Id))
        {
            return app.Path is { } path && System.IO.Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? (path, null)
                : null;
        }
        return IsPlainId(app.Id) ? ("explorer.exe", $@"shell:AppsFolder\{app.Id}") : null;
    }

    /// <summary>Ids are letters, digits and a few signs. Anything else stays out of a command line.</summary>
    private static bool IsPlainId(string id) =>
        id.Length is > 0 and <= 200 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '!');
}
