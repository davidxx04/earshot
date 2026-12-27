using System.Runtime.InteropServices;
using Earshot.Core.Setup;
using Earshot.Host.Remote;

namespace Earshot.Host.Infrastructure;

/// <summary>
/// Makes the window of the panel Earshot in the taskbar: its name, its icon and what a pinned button opens. Browsers give the
/// windows of --app the 16 pixel icon of the page, whatever sizes the page offers, and the taskbar stretches it.
/// </summary>
internal static class PanelTaskbar
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    // The properties of a window that the taskbar reads (System.AppUserModel.*).
    private static readonly Guid AppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const uint RelaunchCommand = 2;
    private const uint RelaunchIcon = 3;
    private const uint RelaunchName = 4;
    private const uint AppId = 5;
    private const ushort VtLpwstr = 31;

    /// <summary>Waits for the window that the browser is opening and marks it. A window that never comes is not an error.</summary>
    /// <param name="before">The windows there were before asking for it: another panel may be open already.</param>
    public static void MarkNewWindow(IReadOnlyCollection<nint> before)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return;
        }
        for (var waited = TimeSpan.Zero; waited < Patience; waited += Interval)
        {
            var window = WindowCatalog.TopLevelWindows().Except(before).FirstOrDefault(IsPanel);
            if (window != 0)
            {
                Mark(window, exe);
                return;
            }
            Thread.Sleep(Interval);
        }
    }

    /// <summary>The id goes last: it is what makes the taskbar read the others.</summary>
    internal static void Mark(nint window, string exe) => WithProperties(window, store =>
    {
        Write(store, RelaunchCommand, $"\"{exe}\"");
        Write(store, RelaunchName, PanelWindow.Title);
        Write(store, RelaunchIcon, $"{exe},0");
        Write(store, AppId, PanelWindow.AppId);
        return true;
    });

    internal static string? ReadAppId(nint window) => WithProperties(window, store => Read(store, AppId));

    internal static string? ReadIcon(nint window) => WithProperties(window, store => Read(store, RelaunchIcon));

    // The title first: it is cheap, and it leaves the other windows of the PC alone.
    private static bool IsPanel(nint window) =>
        Native.IsWindowVisible(window) && WindowCatalog.Title(window) == PanelWindow.Title && PanelWindow.IsUnmarked(PanelWindow.Title, ReadAppId(window));

    private static T? WithProperties<T>(nint window, Func<IPropertyStore, T> use)
    {
        if (SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store) != 0)
        {
            return default; // it was closed
        }
        try
        {
            return use(store);
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static void Write(IPropertyStore store, uint id, string text)
    {
        var value = new PropVariant { Type = VtLpwstr, Text = Marshal.StringToCoTaskMemUni(text) };
        store.SetValue(new PropertyKey(AppUserModel, id), value);
        Marshal.FreeCoTaskMem(value.Text);
    }

    private static string? Read(IPropertyStore store, uint id)
    {
        if (store.GetValue(new PropertyKey(AppUserModel, id), out var value) != 0)
        {
            return null;
        }
        var text = value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Text) : null;
        PropVariantClear(ref value);
        return text;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, in Guid type, out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly record struct PropertyKey(Guid Format, uint Id);

    /// <summary>Only for texts. The last field gives it the size that Windows expects.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        private readonly ushort _reserved1, _reserved2, _reserved3;
        public nint Text;
        private readonly nint _rest;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropVariant value);
        [PreserveSig] int Commit();
    }
}
