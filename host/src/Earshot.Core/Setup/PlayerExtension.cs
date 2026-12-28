namespace Earshot.Core.Setup;

/// <summary>
/// The Earshot extension for Spicetify, a tool that adds extensions to a desktop player. The extension speaks the player bridge
/// with its library part, so the phone gets likes, playlists and search. It lives in a repository of its own; these rules
/// only read the list of extensions in the config of Spicetify.
/// </summary>
public static class PlayerExtension
{
    public const string FileName = "earshot.js";

    /// <summary>The extension that comes with Spicetify. It speaks the bridge without the library, and both would fight for its port.</summary>
    public const string StockBridge = "webnowplaying.js";

    /// <summary>Where the signed versions of the extension are published.</summary>
    public const string Repository = "davidxx04/earshot-spicetify";

    /// <summary>How to install it, for the phone and the panel.</summary>
    public const string InstallPage = "https://github.com/davidxx04/earshot-spicetify#install";

    /// <summary>The extensions turned on in config-xpui.ini: the "extensions" line of [AdditionalOptions], separated by "|".</summary>
    public static IReadOnlyList<string> Enabled(string config)
    {
        var section = "";
        foreach (var raw in config.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }
            var equals = line.IndexOf('=');
            if (section.Equals("AdditionalOptions", StringComparison.OrdinalIgnoreCase) && equals > 0
                && line[..equals].Trim().Equals("extensions", StringComparison.OrdinalIgnoreCase))
            {
                return line[(equals + 1)..].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            }
        }
        return [];
    }

    public static bool IsEnabled(string config, string extension = FileName) =>
        Enabled(config).Any(e => Path.GetFileName(e).Equals(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>The last line a command wrote, without the colors of the terminal: what to show when it fails.</summary>
    public static string LastLine(string output)
    {
        var plain = System.Text.RegularExpressions.Regex.Replace(output, @"\x1B\[[0-9;]*[A-Za-z]", "");
        return plain.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
    }
}
