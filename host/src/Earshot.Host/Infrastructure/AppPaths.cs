namespace Earshot.Host.Infrastructure;

/// <summary>Where Earshot keeps its files.</summary>
public sealed class AppPaths
{
    public AppPaths(string? dataDirectory)
    {
        Data = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Earshot");
        Logs = dataDirectory is null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Earshot", "logs")
            : Path.Combine(dataDirectory, "logs");
    }

    public string Data { get; }
    public string Logs { get; }
    public string Config => Path.Combine(Data, "config.json");

    /// <summary>Secret that protects the settings panel. Only this Windows user can read the folder.</summary>
    public string AdminToken => Path.Combine(Data, "admin-token");
}
