using System.Runtime.InteropServices;
using Earshot.Core.Config;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;

namespace Earshot.Host.Audio;

/// <summary>Changes the default audio output of Windows.</summary>
public interface IAudioOutputSwitcher
{
    /// <summary>True if the virtual cable is installed.</summary>
    bool HasCable { get; }

    /// <summary>Default devices right now, or null if they cannot be read.</summary>
    SavedOutput? GetDefaults();

    /// <summary>True if the virtual cable is the default output.</summary>
    bool IsCableDefault();

    /// <summary>Makes the virtual cable the default output, at full volume and not muted.</summary>
    void SwitchToCable();

    void Restore(SavedOutput output);
}

/// <summary>
/// The real one. Windows has no public API to change the default device, so this uses IPolicyConfig, an undocumented
/// COM interface that the sound control panel itself uses and that open source audio tools have relied on for years.
/// </summary>
public sealed class AudioOutputSwitcher(ILogger<AudioOutputSwitcher> logger) : IAudioOutputSwitcher
{
    private static readonly Role[] Roles = [Role.Console, Role.Multimedia, Role.Communications];

    public bool HasCable
    {
        get
        {
            using var devices = new MMDeviceEnumerator();
            return FindCable(devices) is not null;
        }
    }

    public SavedOutput? GetDefaults()
    {
        using var devices = new MMDeviceEnumerator();
        var ids = Roles.Select(role => DefaultId(devices, role)).ToArray();
        return ids.All(id => id is null) ? null : new SavedOutput(ids[0], ids[1], ids[2]);
    }

    public bool IsCableDefault()
    {
        using var devices = new MMDeviceEnumerator();
        return FindCable(devices) is { } cable && DefaultId(devices, Role.Multimedia) == cable.ID;
    }

    public void SwitchToCable()
    {
        using var devices = new MMDeviceEnumerator();
        if (FindCable(devices) is not { } cable)
        {
            return;
        }
        cable.AudioEndpointVolume.Mute = false;
        cable.AudioEndpointVolume.MasterVolumeLevelScalar = 1f;
        foreach (var role in Roles)
        {
            SetDefault(cable.ID, role);
        }
        logger.LogInformation("Default output: {Device}", cable.FriendlyName);
    }

    public void Restore(SavedOutput output)
    {
        string?[] ids = [output.Console, output.Multimedia, output.Communications];
        for (var i = 0; i < Roles.Length; i++)
        {
            if (ids[i] is { } id)
            {
                SetDefault(id, Roles[i]);
            }
        }
        logger.LogInformation("Default output restored");
    }

    private static MMDevice? FindCable(MMDeviceEnumerator devices) =>
        devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase));

    private static string? DefaultId(MMDeviceEnumerator devices, Role role) =>
        devices.HasDefaultAudioEndpoint(DataFlow.Render, role) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, role).ID : null;

    private void SetDefault(string deviceId, Role role)
    {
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

    /// <summary>Only SetDefaultEndpoint is used. The others are there to keep its position in the interface.</summary>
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
        [PreserveSig] int SetEndpointVisibility();
    }
}

/// <summary>Does nothing to the system. For tests and --safe.</summary>
public sealed class FakeAudioOutputSwitcher : IAudioOutputSwitcher
{
    private static readonly SavedOutput Speakers = new("speakers", "speakers", "headset");
    private static readonly SavedOutput Cable = new("cable", "cable", "cable");

    public SavedOutput Output { get; private set; } = Speakers;

    /// <summary>What was done, in order.</summary>
    public List<string> Log { get; } = [];

    public bool HasCable { get; set; } = true;

    public SavedOutput? GetDefaults() => Output;

    public bool IsCableDefault() => Output == Cable;

    public void SwitchToCable()
    {
        Output = Cable;
        Log.Add("switch");
    }

    public void Restore(SavedOutput output)
    {
        Output = output;
        Log.Add("restore");
    }
}
