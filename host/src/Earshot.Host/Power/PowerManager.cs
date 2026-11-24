using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Earshot.Host.Power;

/// <summary>Keeps the PC awake. Nothing here is permanent: Windows forgets it when the process ends.</summary>
public interface IPowerManager : IDisposable
{
    /// <summary>Replaces what is being asked of Windows.</summary>
    void Apply(bool keepSystemAwake, bool keepDisplayOn);

    /// <summary>Turns the display on if it is off.</summary>
    void WakeDisplay();
}

/// <summary>
/// The real one. SetThreadExecutionState belongs to the thread that calls it, so a thread of its own keeps the
/// request alive.
/// </summary>
public sealed partial class PowerManager : IPowerManager
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x00000001;
    private const uint DisplayRequired = 0x00000002;

    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _thread;

    public PowerManager()
    {
        _thread = new Thread(() =>
        {
            foreach (var action in _work.GetConsumingEnumerable())
            {
                action();
            }
            SetThreadExecutionState(Continuous);
        })
        { IsBackground = true, Name = "Power" };
        _thread.Start();
    }

    public void Apply(bool keepSystemAwake, bool keepDisplayOn) => _work.Add(() => SetThreadExecutionState(
        Continuous | (keepSystemAwake ? SystemRequired : 0) | (keepDisplayOn ? DisplayRequired : 0)));

    public void WakeDisplay() => _work.Add(() =>
    {
        SetThreadExecutionState(DisplayRequired | SystemRequired);
        // Asking for the display keeps it on, but only input turns it on. One pixel there and back is enough.
        Nudge(1);
        Nudge(-1);
    });

    public void Dispose()
    {
        _work.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(1));
    }

    private static void Nudge(int delta) => mouse_event(0x0001, delta, 0, 0, 0);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint state);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, int dx, int dy, uint data, nint extraInfo);
}

/// <summary>Does nothing to the system. For tests and --safe.</summary>
public sealed class FakePowerManager : IPowerManager
{
    public bool KeepSystemAwake { get; private set; }
    public bool KeepDisplayOn { get; private set; }
    public int Wakes { get; private set; }

    public void Apply(bool keepSystemAwake, bool keepDisplayOn) => (KeepSystemAwake, KeepDisplayOn) = (keepSystemAwake, keepDisplayOn);

    public void WakeDisplay() => Wakes++;

    public void Dispose()
    {
    }
}
