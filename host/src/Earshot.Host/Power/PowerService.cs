using Earshot.Core.Config;

namespace Earshot.Host.Power;

/// <summary>Combines the options of the user with whether the remote view is open.</summary>
public sealed class PowerService : IDisposable
{
    private readonly IPowerManager _power;
    private readonly ConfigStore _config;
    private bool _remoteViewOpen;

    public PowerService(IPowerManager power, ConfigStore config)
    {
        _power = power;
        _config = config;
    }

    public void Start()
    {
        _config.Changed += Apply;
        Apply();
    }

    /// <summary>The remote view needs the display: a window is not drawn while it is off.</summary>
    public void SetRemoteViewOpen(bool open)
    {
        _remoteViewOpen = open;
        if (open)
        {
            _power.WakeDisplay();
        }
        Apply();
    }

    public void Dispose()
    {
        _config.Changed -= Apply;
        _power.Dispose();
    }

    private void Apply()
    {
        var options = _config.Read(c => (c.Power.PreventSleep, c.Power.KeepDisplayOn));
        _power.Apply(options.PreventSleep, options.KeepDisplayOn || _remoteViewOpen);
    }
}
