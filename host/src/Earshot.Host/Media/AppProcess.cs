using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using Earshot.Core.Media;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace Earshot.Host.Media;

/// <summary>
/// Finds the exe of a media app. The Windows media controls give only an id, and many apps (those built on Chromium, among
/// others) use an id that says nothing about where they are.
/// </summary>
internal static class AppProcess
{
    /// <summary>The exe of a running app, by the name of its exe.</summary>
    public static string? ByName(string exeName)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName));
        try
        {
            return processes.Select(ExeOf).FirstOrDefault(path => path is not null);
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// The exe of the app that sounds now, or the loudest if several do. Asked once, when a new app starts to play: that app is
    /// the one making the sound.
    /// </summary>
    public static string? Playing()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var loudest = (Id: 0u, Peak: -1f);
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        using var session = sessions[i];
                        var id = session.GetProcessID;
                        // 0 is the sounds of Windows itself.
                        if (session.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive || id == 0 || id == Environment.ProcessId)
                        {
                            continue;
                        }
                        var peak = session.AudioMeterInformation.MasterPeakValue;
                        if (peak > loudest.Peak)
                        {
                            loudest = (id, peak);
                        }
                    }
                }
            }
            if (loudest.Id == 0)
            {
                return null;
            }
            using var process = Process.GetProcessById((int)loudest.Id);
            return ExeOf(process);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException)
        {
            // No audio device, or the app has just closed.
            return null;
        }
    }

    /// <summary>
    /// True if opening this exe brings a player back: a program with windows, and not a web browser, which would open without the
    /// page that played.
    /// </summary>
    public static bool CanOffer(string exe)
    {
        try
        {
            var start = new byte[4096];
            using (var file = File.OpenRead(exe))
            {
                start = start[..file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)];
            }
            return PlayerApps.IsWindowedExe(start) && !PlayerApps.IsBrowser(exe, BrowserCommands());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Moved, uninstalled or not ours to read.
            return false;
        }
    }

    /// <summary>The commands that open the web browsers of the PC, as they register themselves.</summary>
    private static IEnumerable<string> BrowserCommands()
    {
        (RegistryHive, RegistryView)[] places = [(RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32)];
        foreach (var (hive, view) in places)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var browsers = root.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
            foreach (var name in browsers?.GetSubKeyNames() ?? [])
            {
                using var command = browsers!.OpenSubKey($@"{name}\shell\open\command");
                if (command?.GetValue(null) is string text)
                {
                    yield return Environment.ExpandEnvironmentVariables(text);
                }
            }
        }
    }

    /// <summary>The name the exe gives itself, as Windows shows it, or else the name of the file.</summary>
    public static string NameOf(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var name = new[] { info.FileDescription, info.ProductName }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();
            if (name is { Length: <= 40 })
            {
                return name;
            }
        }
        catch (FileNotFoundException)
        {
            // Moved or uninstalled.
        }
        return Path.GetFileNameWithoutExtension(exe);
    }

    private static string? ExeOf(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Closed, or not ours to look at.
            return null;
        }
    }
}
