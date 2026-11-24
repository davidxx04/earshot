using Earshot.Core.Config;
using Earshot.Host.Power;

namespace Earshot.Tests.Host;

public sealed class PowerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-power-").FullName;
    private readonly FakePowerManager _power = new();
    private readonly ConfigStore _config;
    private readonly PowerService _service;

    public PowerTests()
    {
        _config = new ConfigStore(Path.Combine(_folder, "config.json"));
        _service = new PowerService(_power, _config);
        _service.Start();
    }

    public void Dispose()
    {
        _service.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void By_default_the_pc_does_not_sleep_and_the_display_can_turn_off()
    {
        Assert.True(_power.KeepSystemAwake);
        Assert.False(_power.KeepDisplayOn);
    }

    [Fact]
    public void Opening_the_remote_view_wakes_the_display_and_keeps_it_on_until_it_is_closed()
    {
        _service.SetRemoteViewOpen(true);
        Assert.Equal(1, _power.Wakes);
        Assert.True(_power.KeepDisplayOn);
        _service.SetRemoteViewOpen(false);
        Assert.False(_power.KeepDisplayOn);
        Assert.Equal(1, _power.Wakes);
    }

    [Fact]
    public void Follows_the_options()
    {
        _config.Update(c =>
        {
            c.Power.PreventSleep = false;
            c.Power.KeepDisplayOn = true;
        });
        Assert.False(_power.KeepSystemAwake);
        Assert.True(_power.KeepDisplayOn);
        _service.SetRemoteViewOpen(true);
        _service.SetRemoteViewOpen(false);
        Assert.True(_power.KeepDisplayOn);
    }
}
