using Earshot.Core.Remote;

namespace Earshot.Host.Remote;

/// <summary>The window being shown: where it is, and how to bring it to the front.</summary>
internal sealed unsafe class TargetWindow(nint handle)
{
    private const int DefaultDpi = 96;
    private static readonly TimeSpan ForegroundTimeout = TimeSpan.FromMilliseconds(400);

    public nint Handle => handle;

    public bool Exists => Native.IsWindow(handle) && Native.IsWindowVisible(handle);

    public bool IsMinimized => Native.IsIconic(handle);

    public double Scale => Math.Max(1u, Native.GetDpiForWindow(handle)) / (double)DefaultDpi;

    public bool IsForeground => Native.GetAncestor(Native.GetForegroundWindow(), Native.GaRoot) == handle;

    /// <summary>The content of the window, without title bar and borders, in pixels of the desktop: what the phone shows.</summary>
    public PixelRect ClientArea => WindowArea.Visible(WholeClientArea, FrameBounds);

    /// <summary>The whole window as it is drawn, without its shadow. This is what Windows captures.</summary>
    public PixelRect FrameBounds
    {
        get
        {
            Native.Rect rect;
            return Native.DwmGetWindowAttribute(handle, Native.DwmaExtendedFrameBounds, &rect, sizeof(Native.Rect)) == 0 ? rect.ToPixelRect() : WholeClientArea;
        }
    }

    /// <summary>The client area as Windows gives it, which can go a little past the frame.</summary>
    private PixelRect WholeClientArea
    {
        get
        {
            var origin = default(Native.Point);
            if (Native.GetClientRect(handle, out var rect) == 0 || Native.ClientToScreen(handle, ref origin) == 0)
            {
                return default;
            }
            return new PixelRect(origin.X, origin.Y, rect.Right, rect.Bottom);
        }
    }

    /// <summary>True if what is on the screen at that pixel belongs to this window, and not to another one on top of it.</summary>
    public bool IsAt(int x, int y) =>
        Native.GetAncestor(Native.WindowFromPoint(new Native.Point { X = x, Y = y }), Native.GaRoot) == handle;

    /// <summary>Leaves the window ready to be shown: not minimized, inside some monitor, and in front.</summary>
    public void Prepare()
    {
        if (IsMinimized)
        {
            Native.ShowWindow(handle, Native.SwRestore);
        }
        MoveInsideSomeMonitor();
        BringToFront();
    }

    /// <summary>
    /// Windows does not let a background program take the foreground easily. These are the usual ways, from the gentlest to the
    /// most insistent: ask, ask while sharing the input queue with whoever has it now, and minimize and restore the
    /// window, which makes Windows activate it.
    /// </summary>
    public bool BringToFront()
    {
        if (IsMinimized)
        {
            Native.ShowWindow(handle, Native.SwRestore);
        }
        if (IsForeground)
        {
            return true;
        }
        Native.SetForegroundWindow(handle);
        if (WaitForeground())
        {
            return true;
        }

        var current = Native.GetCurrentThreadId();
        var foreground = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
        var attached = foreground != 0 && foreground != current && Native.AttachThreadInput(current, foreground, 1) != 0;
        Native.BringWindowToTop(handle);
        Native.ShowWindow(handle, Native.SwShow);
        Native.SetForegroundWindow(handle);
        if (attached)
        {
            Native.AttachThreadInput(current, foreground, 0);
        }
        if (WaitForeground())
        {
            return true;
        }

        Native.ShowWindow(handle, Native.SwMinimize);
        Native.ShowWindow(handle, Native.SwRestore);
        Native.SetForegroundWindow(handle);
        return WaitForeground();
    }

    /// <summary>A window can be left outside of every monitor when one is unplugged.</summary>
    private void MoveInsideSomeMonitor()
    {
        if (Native.MonitorFromWindow(handle, Native.MonitorDefaultToNull) != 0)
        {
            return;
        }
        var info = new Native.MonitorInfo { Size = sizeof(Native.MonitorInfo) };
        Native.GetMonitorInfo(Native.MonitorFromWindow(handle, Native.MonitorDefaultToPrimary), ref info);
        Native.GetWindowRect(handle, out var rect);
        var work = info.Work.ToPixelRect();
        var width = Math.Min(rect.Right - rect.Left, work.Width);
        var height = Math.Min(rect.Bottom - rect.Top, work.Height);
        Native.SetWindowPos(handle, 0, work.Left, work.Top, width, height, Native.SwpNoZOrder | Native.SwpNoActivate);
    }

    private bool WaitForeground()
    {
        var start = TimeProvider.System.GetTimestamp();
        while (!IsForeground)
        {
            if (TimeProvider.System.GetElapsedTime(start) > ForegroundTimeout)
            {
                return false;
            }
            Thread.Sleep(10);
        }
        return true;
    }
}
