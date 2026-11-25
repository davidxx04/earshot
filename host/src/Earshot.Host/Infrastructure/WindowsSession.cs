using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Earshot.Host.Infrastructure;

/// <summary>What Windows is doing with the session of the user. It only reads.</summary>
internal static partial class WindowsSession
{
    private const string RestartKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";

    private const int CurrentSession = -1;
    private const int SessionInfoEx = 25;

    /// <summary>Where SessionFlags is inside WTSINFOEXW: after the level (aligned to 8), the session id and its state.</summary>
    private const int SessionFlagsOffset = 16;

    private const int Locked = 0;

    /// <summary>The lock screen is in front.</summary>
    public static bool IsLocked()
    {
        if (!WTSQuerySessionInformation(0, CurrentSession, SessionInfoEx, out var info, out var bytes))
        {
            return false;
        }
        try
        {
            return bytes >= SessionFlagsOffset + sizeof(int) && Marshal.ReadInt32(info, SessionFlagsOffset) == Locked;
        }
        finally
        {
            WTSFreeMemory(info);
        }
    }

    /// <summary>An update is waiting for a restart, so Windows may do it by itself at any moment.</summary>
    public static bool IsRestartPending()
    {
        using var key = Registry.LocalMachine.OpenSubKey(RestartKey);
        return key is not null;
    }

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformation(nint server, int session, int infoClass, out nint buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memory);
}
