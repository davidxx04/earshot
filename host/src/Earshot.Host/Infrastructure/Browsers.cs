using Earshot.Core.Media;
using Microsoft.Win32;

namespace Earshot.Host.Infrastructure;

/// <summary>The web browsers of the PC, as they register themselves in Windows.</summary>
internal static class Browsers
{
    /// <summary>The commands that open them.</summary>
    public static IEnumerable<string> Commands()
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

    /// <summary>Their exes that are still there.</summary>
    public static IEnumerable<string> Installed() =>
        Commands().Select(PlayerApps.ExeOfCommand).OfType<string>().Where(File.Exists);

    /// <summary>The exe of the browser that opens links, or null if Windows does not say.</summary>
    public static string? Default()
    {
        using var choice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice");
        if (choice?.GetValue("ProgId") is not string progId)
        {
            return null;
        }
        using var command = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
        return command?.GetValue(null) is string text && PlayerApps.ExeOfCommand(Environment.ExpandEnvironmentVariables(text)) is { } exe && File.Exists(exe)
            ? exe
            : null;
    }
}
