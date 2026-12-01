using Earshot.Core.Config;

namespace Earshot.Host.Infrastructure;

/// <summary>Where Earshot keeps its files.</summary>
public sealed class AppPaths
{
    public AppPaths(string? dataDirectory)
    {
        Data = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Product.Name);
        var local = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.Name);
        Logs = Path.Combine(local, "logs");
        Ffmpeg = Path.Combine(local, "ffmpeg", "ffmpeg.exe");
    }

    public string Data { get; }
    public string Logs { get; }

    /// <summary>Where the assistant downloads FFmpeg, if the PC had none.</summary>
    public string Ffmpeg { get; }

    public string Config => Path.Combine(Data, "config.json");

    /// <summary>Secret that protects the settings panel. Only this Windows user can read the folder.</summary>
    public string AdminToken => Path.Combine(Data, "admin-token");

    /// <summary>Private key of this PC for the phones (<c>HostIdentity</c>). Same folder, same protection.</summary>
    public string PeerKey => Path.Combine(Data, "peer-key.pem");
}
