using Earshot.Core.Config;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Audio;

/// <summary>
/// Switches the default output to the virtual cable and back. The previous output is saved in the config first, so it can
/// be restored in the next start if the program is killed while switched.
/// </summary>
public sealed class OutputSwitchService(IAudioOutputSwitcher switcher, ConfigStore config, ILogger<OutputSwitchService> logger)
{
    private static readonly SavedOutput Nothing = new(null, null, null);

    private readonly Lock _lock = new();

    public bool HasCable
    {
        get
        {
            try
            {
                return switcher.CableId is not null;
            }
            catch (Exception e)
            {
                logger.LogInformation("Audio devices not available: {Message}", e.Message);
                return false;
            }
        }
    }

    /// <summary>Id of "CABLE In 16ch" while it is enabled, or null.</summary>
    public string? ExtraCableId
    {
        get
        {
            try
            {
                return switcher.ExtraCableId;
            }
            catch (Exception e)
            {
                logger.LogInformation("Audio devices not available: {Message}", e.Message);
                return null;
            }
        }
    }

    /// <summary>Disables "CABLE In 16ch". Throws if Windows refuses.</summary>
    public void HideExtraCable() => switcher.HideExtraCable();

    public void Switch() => Try("switched", () =>
    {
        if (switcher.CableId is not { } cable || switcher.GetDefaults() is not { } previous || previous.Multimedia == cable)
        {
            return;
        }
        config.Update(c => c.Audio.PreviousOutput = previous);
        switcher.PrepareCable();
        switcher.SetDefaults(new SavedOutput(cable, cable, cable));
        logger.LogInformation("Default output: the virtual cable");
    });

    public void Restore() => Try("restored", () =>
    {
        if (config.Read(c => c.Audio.PreviousOutput) is not { } previous)
        {
            return;
        }
        if (switcher.CableId is { } cable && switcher.GetDefaults() is { } current)
        {
            // Only the roles that are still on the cable. If the user chose another output meanwhile, that choice wins.
            var pending = OnCable(current, cable, previous);
            if (pending != Nothing)
            {
                switcher.SetDefaults(pending);
            }

            // The previous output may have been unplugged. Any other is better than silence.
            if (switcher.GetDefaults() is { } now && OnCable(now, cable, previous) is var stuck && stuck != Nothing)
            {
                var other = switcher.FindOther();
                logger.LogWarning("The previous output is not available, using another one");
                switcher.SetDefaults(new SavedOutput(
                    stuck.Console is null ? null : other, stuck.Multimedia is null ? null : other, stuck.Communications is null ? null : other));
            }
        }
        config.Update(c => c.Audio.PreviousOutput = null);
        logger.LogInformation("Default output restored");
    });

    /// <summary>For each role that is on the cable and was not before, the device it has to go back to. Null for the rest.</summary>
    private static SavedOutput OnCable(SavedOutput current, string cable, SavedOutput previous)
    {
        string? Back(string? now, string? before) => now == cable && before != cable ? before : null;
        return new SavedOutput(
            Back(current.Console, previous.Console), Back(current.Multimedia, previous.Multimedia), Back(current.Communications, previous.Communications));
    }

    private void Try(string what, Action action)
    {
        lock (_lock)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                // Audio drivers and the config file can fail in many ways, and none of them should stop the program.
                logger.LogError(e, "The audio output could not be {What}", what);
            }
        }
    }
}
