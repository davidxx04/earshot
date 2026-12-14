namespace Earshot.Core.Config;

/// <summary>Everything the user can configure. Saved as JSON by <see cref="ConfigStore"/>.</summary>
public sealed class EarshotConfig
{
    public PortsConfig Ports { get; set; } = new();
    public AudioConfig Audio { get; set; } = new();
    public PlaybackConfig Playback { get; set; } = new();
    public BridgeConfig Bridge { get; set; } = new();
    public PowerConfig Power { get; set; } = new();
    public RemoteConfig Remote { get; set; } = new();
    public NetworkConfig Network { get; set; } = new();
    public SetupConfig Setup { get; set; } = new();
    public UpdatesConfig Updates { get; set; } = new();
    public List<DeviceRecord> Devices { get; set; } = [];
}

public sealed class PortsConfig
{
    /// <summary>The only port the Tailscale proxy points at.</summary>
    public int Public { get; set; } = 47821;

    /// <summary>Settings panel. Loopback only, never proxied.</summary>
    public int Admin { get; set; } = 47822;

    /// <summary>WebNowPlaying server. Loopback only, never proxied.</summary>
    public int Bridge { get; set; } = 8974;
}

public sealed class AudioConfig
{
    /// <summary>Full path to ffmpeg.exe. Empty means "look for it".</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Make the virtual cable the default output while somebody listens.</summary>
    public bool SwitchOutput { get; set; } = true;

    /// <summary>Raise quiet audio, as when the player is not at full volume.</summary>
    public bool AutoLevel { get; set; } = true;

    /// <summary>
    /// Default output to go back to. Saved before switching so that it can be restored
    /// even if the program was killed while switched.
    /// </summary>
    public SavedOutput? PreviousOutput { get; set; }
}

/// <summary>Default output device ids, one per Windows role.</summary>
public sealed record SavedOutput(string? Console, string? Multimedia, string? Communications);

public sealed class PlaybackConfig
{
    /// <summary>Pause the source app when nobody is listening.</summary>
    public bool AutoPause { get; set; } = true;

    /// <summary>How long to wait without listeners before pausing and restoring the output.</summary>
    public int GraceSeconds { get; set; } = 20;

    /// <summary>Resume automatically only if the listener comes back within this time.</summary>
    public int ResumeWindowHours { get; set; } = 6;

    /// <summary>Windows media session fixed by the user (its AppUserModelId). Empty means the current one.</summary>
    public string? PinnedSession { get; set; }

    /// <summary>Media apps that have played here, most recent first, so the phone can open one when none is open.</summary>
    public List<Earshot.Core.Media.PlayerApp> RecentPlayers { get; set; } = [];
}

public sealed class BridgeConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>Origins allowed to connect. Empty means any.</summary>
    public List<string> AllowedOrigins { get; set; } = [];
}

public sealed class PowerConfig
{
    public bool PreventSleep { get; set; } = true;
    public bool KeepDisplayOn { get; set; }
}

public sealed class RemoteConfig
{
    /// <summary>Process name of the window shown in the remote view. Titles change, process names do not.</summary>
    public string? TargetProcess { get; set; }
}

public sealed class NetworkConfig
{
    /// <summary>Extra host names accepted on the public port, besides loopback and the MagicDNS name.</summary>
    public List<string> ExtraHosts { get; set; } = [];
}

public sealed class SetupConfig
{
    public bool Completed { get; set; }

    /// <summary>True only when Earshot itself created the Tailscale route, so "Undo setup" removes just that one.</summary>
    public bool ServeRouteCreated { get; set; }

    /// <summary>HTTPS port of the route Earshot created.</summary>
    public int ServeHttpsPort { get; set; } = 443;

    /// <summary>The audio driver was installed without its window. If it did not work, the next attempt shows it.</summary>
    public bool CableTriedSilently { get; set; }
}

public sealed class UpdatesConfig
{
    /// <summary>Look for new versions every few hours and install them when nobody is listening.</summary>
    public bool Automatic { get; set; } = true;

    /// <summary>GitHub repository whose releases are the versions of Earshot.</summary>
    public string Repository { get; set; } = "davidxx04/earshot";
}

/// <summary>A paired phone. Only the hash of its token is stored.</summary>
public sealed class DeviceRecord
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset PairedAt { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}
