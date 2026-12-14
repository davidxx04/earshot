using System.Buffers.Binary;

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

    /// <summary>The value of a PE header for a program with windows; a console program has 3.</summary>
    private const ushort WindowsSubsystem = 2;

    /// <summary>The list with this app first.</summary>
    public static List<PlayerApp> Add(IEnumerable<PlayerApp> list, PlayerApp app) => Unique([app, .. list]);

    /// <summary>
    /// Each app once, where it first appears, and no more than <see cref="Max"/>. Windows can give one app several ids (it
    /// depends on how it was started), so the same exe is the same app.
    /// </summary>
    public static List<PlayerApp> Unique(IEnumerable<PlayerApp> list)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return list.Where(p => ids.Add(p.Id) && (p.Path is null || exes.Add(p.Path))).Take(Max).ToList();
    }

    /// <summary>
    /// True if the exe opens windows, from the first bytes of the file (its PE header). A console program would open an empty
    /// terminal: those that play are tools, like the browsers that run tests.
    /// </summary>
    public static bool IsWindowedExe(ReadOnlySpan<byte> start)
    {
        if (start.Length < 0x40 || start[0] != 'M' || start[1] != 'Z')
        {
            return false;
        }
        var header = BinaryPrimitives.ReadInt32LittleEndian(start[0x3C..]);
        // The signature (4 bytes) and the file header (20) come first. The subsystem is at 68 in the optional header, in 32 and 64 bits.
        var subsystem = (long)header + 4 + 20 + 68;
        if (header < 0x40 || subsystem + 2 > start.Length || !start.Slice(header, 4).SequenceEqual("PE\0\0"u8))
        {
            return false;
        }
        return BinaryPrimitives.ReadUInt16LittleEndian(start[(int)subsystem..]) == WindowsSubsystem;
    }

    /// <summary>
    /// True if the exe is one of the web browsers of the PC, given by the commands that open them. Opening a browser would not bring
    /// back the page that played, so they are not offered.
    /// </summary>
    public static bool IsBrowser(string exe, IEnumerable<string> browserCommands) =>
        browserCommands.Select(ExeOfCommand).Any(browser => string.Equals(browser, exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>The exe of a command line as Windows keeps it: in quotes, or plain up to ".exe".</summary>
    public static string? ExeOfCommand(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }
        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : null;
    }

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
