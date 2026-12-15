using Earshot.Core.Config;

namespace Earshot.Host.Infrastructure;

/// <summary>Finds ffmpeg.exe. Looked up every time, because the user may install it while Earshot is running.</summary>
public sealed class FfmpegLocator(ConfigStore config, AppPaths paths)
{
    public string? Find()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        IEnumerable<string?> candidates =
        [
            Environment.GetEnvironmentVariable("EARSHOT_FFMPEG"),
            config.Read(c => c.Audio.FfmpegPath),
            // Not the folder of this program: on the first run that is Downloads, where any page can leave an ffmpeg.exe.
            paths.Ffmpeg,
            .. SearchPath(EnvironmentVariableTarget.Process),
            // Right after an installation, the new PATH is only visible in the registry.
            .. SearchPath(EnvironmentVariableTarget.User),
            .. SearchPath(EnvironmentVariableTarget.Machine),
            Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
        ];
        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    private static IEnumerable<string> SearchPath(EnvironmentVariableTarget target) =>
        (Environment.GetEnvironmentVariable("PATH", target) ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), "ffmpeg.exe"));
}
