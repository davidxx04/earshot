using System.Runtime.InteropServices;
using Earshot.Core.Config;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Audio;

/// <summary>
/// Switches the default output to the virtual cable and back. The previous output is saved in the config first, so it can
/// be restored in the next start if the program is killed while switched.
/// </summary>
public sealed class OutputSwitchService(IAudioOutputSwitcher switcher, ConfigStore config, ILogger<OutputSwitchService> logger)
{
    public bool HasCable => Try(() => switcher.HasCable);

    public void Switch() => Try(() =>
    {
        if (!switcher.HasCable || switcher.IsCableDefault())
        {
            return false;
        }
        if (switcher.GetDefaults() is not { } previous)
        {
            return false;
        }
        config.Update(c => c.Audio.PreviousOutput = previous);
        switcher.SwitchToCable();
        return true;
    });

    public void Restore() => Try(() =>
    {
        if (config.Read(c => c.Audio.PreviousOutput) is not { } previous)
        {
            return false;
        }
        // If the user chose another output meanwhile, that choice wins.
        if (switcher.IsCableDefault())
        {
            switcher.Restore(previous);
        }
        config.Update(c => c.Audio.PreviousOutput = null);
        return true;
    });

    private bool Try(Func<bool> action)
    {
        try
        {
            return action();
        }
        catch (COMException e)
        {
            logger.LogError("Audio output: {Message}", e.Message);
            return false;
        }
    }
}
