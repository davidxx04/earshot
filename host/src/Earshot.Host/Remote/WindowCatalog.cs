using Earshot.Core.Remote;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Earshot.Host.Infrastructure;

namespace Earshot.Host.Remote;

public sealed record WindowInfo(nint Handle, string ProcessName, string Title);

/// <summary>The windows that can be shown in the remote view.</summary>
/// <param name="onlyProcess">If it has a value, the windows of other programs do not exist for Earshot. Safe mode uses it.</param>
public sealed unsafe class WindowCatalog(string? onlyProcess)
{
    private static readonly string[] ShellClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow"];

    /// <summary>Windows that a user would see in the taskbar, the front ones first.</summary>
    public IReadOnlyList<WindowInfo> List() => TopLevelWindows()
        .Where(IsAppWindow)
        .Select(Describe)
        .OfType<WindowInfo>()
        .ToList();

    public WindowInfo? Find(nint handle) => List().FirstOrDefault(w => w.Handle == handle);

    /// <summary>
    /// Window of a program. Titles change all the time, so programs are remembered by process name. Returns the biggest one,
    /// which is the main one when a program has several.
    /// </summary>
    public WindowInfo? FindByProcess(string processName) => List()
        .Where(w => string.Equals(w.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(w => Native.IsIconic(w.Handle) ? 0 : Area(w.Handle))
        .FirstOrDefault();

    /// <summary>Icon of a window as a PNG, or null.</summary>
    public byte[]? ReadIcon(nint handle)
    {
        try
        {
            using var icon = LoadIcon(handle);
            if (icon is null)
            {
                return null;
            }
            using var bitmap = icon.ToBitmap();
            return ImageEncoding.ToPng(bitmap);
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or Win32Exception or IOException)
        {
            return null;
        }
    }

    private static Icon? LoadIcon(nint handle)
    {
        Native.SendMessageTimeout(handle, Native.WmGetIcon, 1, 0, Native.SmtoAbortIfHung, 200, out var icon);
        if (icon == 0)
        {
            icon = Native.GetClassLong(handle, Native.GclpHIcon);
        }
        if (icon != 0)
        {
            return (Icon)Icon.FromHandle(icon).Clone();
        }
        Native.GetWindowThreadProcessId(handle, out var processId);
        using var process = OpenProcess(processId);
        return process?.MainModule?.FileName is { } file ? Icon.ExtractAssociatedIcon(file) : null;
    }

    private static List<nint> TopLevelWindows()
    {
        var windows = new List<nint>();
        var handle = GCHandle.Alloc(windows);
        Native.EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        handle.Free();
        return windows;
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint parameter)
    {
        ((List<nint>)GCHandle.FromIntPtr(parameter).Target!).Add(window);
        return 1;
    }

    private static bool IsAppWindow(nint window)
    {
        if (!Native.IsWindowVisible(window))
        {
            return false;
        }
        var style = Native.GetWindowLong(window, Native.GwlExStyle);
        var isApp = (style & Native.WsExAppWindow) != 0;
        if ((style & Native.WsExToolWindow) != 0 || (Native.GetWindow(window, Native.GwOwner) != 0 && !isApp))
        {
            return false;
        }
        // Cloaked windows are visible for Windows but not on the screen: other desktops, suspended apps...
        int cloaked = 0;
        Native.DwmGetWindowAttribute(window, Native.DwmaCloaked, &cloaked, sizeof(int));
        return cloaked == 0 && !ShellClasses.Contains(ClassName(window));
    }

    private WindowInfo? Describe(nint window)
    {
        var title = Title(window);
        Native.GetWindowThreadProcessId(window, out var processId);
        if (title.Length == 0 || processId == Environment.ProcessId)
        {
            return null;
        }
        using var process = OpenProcess(processId);
        var name = process?.ProcessName;
        if (name == "ApplicationFrameHost" && FindHostedProcess(window, processId) is { } hosted)
        {
            name = hosted; // store apps live inside a frame of the system
        }
        if (name is null || (onlyProcess is not null && !string.Equals(name, onlyProcess, StringComparison.OrdinalIgnoreCase))
            || !RemoteWindowPolicy.IsAllowed(name, title))
        {
            return null;
        }
        return new WindowInfo(window, name, title);
    }

    private static string? FindHostedProcess(nint frame, uint frameProcess)
    {
        var children = new List<nint>();
        var handle = GCHandle.Alloc(children);
        Native.EnumChildWindows(frame, &Collect, GCHandle.ToIntPtr(handle));
        handle.Free();
        foreach (var child in children)
        {
            Native.GetWindowThreadProcessId(child, out var processId);
            if (processId != frameProcess)
            {
                using var process = OpenProcess(processId);
                return process?.ProcessName;
            }
        }
        return null;
    }

    private static Process? OpenProcess(uint id)
    {
        try
        {
            return Process.GetProcessById((int)id);
        }
        catch (ArgumentException)
        {
            return null; // it just ended
        }
    }

    private static long Area(nint window)
    {
        Native.GetWindowRect(window, out var rect);
        return (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
    }

    private static string Title(nint window)
    {
        var buffer = stackalloc char[300];
        return new string(buffer, 0, Native.GetWindowText(window, buffer, 300));
    }

    private static string ClassName(nint window)
    {
        var buffer = stackalloc char[200];
        return new string(buffer, 0, Native.GetClassName(window, buffer, 200));
    }
}
