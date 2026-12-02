using System.Runtime.InteropServices;
using Earshot.Core.Config;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;

namespace Earshot.Host.Audio;

/// <summary>Reads and changes the default audio output of Windows. It decides nothing: see <see cref="OutputSwitchService"/>.</summary>
public interface IAudioOutputSwitcher
{
    /// <summary>Id of the virtual cable, or null if it is not installed.</summary>
    string? CableId { get; }

    /// <summary>Id of "CABLE In 16ch", a second entry of the same cable for programs with many channels, while it is enabled.</summary>
    string? ExtraCableId { get; }

    /// <summary>Default devices right now, or null if they cannot be read.</summary>
    SavedOutput? GetDefaults();

    /// <summary>Changes the default devices. The roles that are null are left alone.</summary>
    void SetDefaults(SavedOutput output);

    /// <summary>Leaves the cable at full volume and not muted.</summary>
    void PrepareCable();

    /// <summary>Disables "CABLE In 16ch", as the sound settings of Windows do. It needs no administrator.</summary>
    void HideExtraCable();

    /// <summary>Id of some output that works and is not the cable, or null if there is none.</summary>
    string? FindOther();
}

/// <summary>
/// The real one. Windows has no public API to change the default device, so this uses IPolicyConfig, an undocumented
/// COM interface that the sound control panel itself uses and that open source audio tools have relied on for years.
/// </summary>
public sealed class AudioOutputSwitcher(ILogger<AudioOutputSwitcher> logger) : IAudioOutputSwitcher
{
    public string? CableId
    {
        get
        {
            using var devices = new MMDeviceEnumerator();
            return Outputs(devices).FirstOrDefault(IsCable)?.ID;
        }
    }

    public string? ExtraCableId
    {
        get
        {
            using var devices = new MMDeviceEnumerator();
            return Outputs(devices).FirstOrDefault(d => d.FriendlyName.StartsWith("CABLE In 16", StringComparison.OrdinalIgnoreCase))?.ID;
        }
    }

    public SavedOutput? GetDefaults()
    {
        using var devices = new MMDeviceEnumerator();
        var output = new SavedOutput(DefaultId(devices, Role.Console), DefaultId(devices, Role.Multimedia), DefaultId(devices, Role.Communications));
        return output is { Console: null, Multimedia: null, Communications: null } ? null : output;
    }

    public void SetDefaults(SavedOutput output)
    {
        SetDefault(output.Console, Role.Console);
        SetDefault(output.Multimedia, Role.Multimedia);
        SetDefault(output.Communications, Role.Communications);
    }

    public void PrepareCable()
    {
        using var devices = new MMDeviceEnumerator();
        if (Outputs(devices).FirstOrDefault(IsCable) is { } cable)
        {
            cable.AudioEndpointVolume.Mute = false;
            cable.AudioEndpointVolume.MasterVolumeLevelScalar = 1f;
        }
    }

    public string? FindOther()
    {
        using var devices = new MMDeviceEnumerator();
        return Outputs(devices).FirstOrDefault(d => !IsCable(d))?.ID;
    }

    public void HideExtraCable()
    {
        if (ExtraCableId is not { } id)
        {
            return;
        }
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            // Disabling the device with pnputil does not do it: Windows keeps the output in the list.
            var result = policy.SetEndpointVisibility(id, visible: 0);
            if (result != 0)
            {
                throw new COMException("Windows did not disable CABLE In 16ch", result);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }

    private static IEnumerable<MMDevice> Outputs(MMDeviceEnumerator devices) => devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

    private static bool IsCable(MMDevice device) => device.FriendlyName.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase);

    private static string? DefaultId(MMDeviceEnumerator devices, Role role) =>
        devices.HasDefaultAudioEndpoint(DataFlow.Render, role) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, role).ID : null;

    private void SetDefault(string? deviceId, Role role)
    {
        if (deviceId is null)
        {
            return;
        }
        var policy = (IPolicyConfig)new PolicyConfigClient();
        var result = policy.SetDefaultEndpoint(deviceId, role);
        if (result != 0)
        {
            logger.LogWarning("Could not set the default output ({Role}): 0x{Result:X8}", role, result);
        }
        Marshal.ReleaseComObject(policy);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient;

    /// <summary>Only the last two are used. The others are there to keep their position in the interface.</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }
}

/// <summary>Does nothing to the system. For tests and --safe.</summary>
public sealed class FakeAudioOutputSwitcher : IAudioOutputSwitcher
{
    private const string Cable = "cable";

    private readonly Lock _lock = new();

    public SavedOutput Output { get; set; } = new("speakers", "speakers", "headset");

    /// <summary>What was done, in order.</summary>
    public List<string> Log { get; } = [];

    public bool HasCable { get; set; } = true;

    /// <summary>Devices that are not connected any more. Windows refuses to use them.</summary>
    public HashSet<string> Missing { get; } = [];

    /// <summary>Thrown by the next change, to see what happens when Windows fails.</summary>
    public Exception? Failure { get; set; }

    public string? CableId => HasCable ? Cable : null;

    public string? ExtraCableId { get; set; }

    public bool IsCableDefault => Output.Multimedia == Cable;

    public SavedOutput? GetDefaults() => Output;

    public void SetDefaults(SavedOutput output)
    {
        lock (_lock)
        {
            if (Failure is { } failure)
            {
                Failure = null;
                throw failure;
            }
            Output = new SavedOutput(
                Pick(output.Console, Output.Console), Pick(output.Multimedia, Output.Multimedia), Pick(output.Communications, Output.Communications));
            Log.Add(output.Multimedia == Cable ? "switch" : "restore");
        }
    }

    public void PrepareCable()
    {
    }

    public void HideExtraCable()
    {
        ExtraCableId = null;
        Log.Add("hide extra cable");
    }

    public string? FindOther() => "other";

    private string? Pick(string? wanted, string? current) => wanted is null || Missing.Contains(wanted) ? current : wanted;
}
