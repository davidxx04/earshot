using Earshot.Core.Config;
using Microsoft.Win32;

namespace Earshot.Host.Setup;

/// <summary>Starting with Windows.</summary>
public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void Set(bool enabled);
}

/// <summary>The Run key of the current user, which needs no administrator rights.</summary>
public sealed class StartupRegistration(IProgramInstaller program) : IStartupRegistration
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = Product.Name;

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) is string;
        }
    }

    public void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (enabled)
        {
            // The installed copy, because the folder of downloads does not last.
            key.SetValue(ValueName, $"\"{(File.Exists(program.Target) ? program.Target : Environment.ProcessPath)}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>Does nothing to the system. For tests and --safe.</summary>
public sealed class FakeStartupRegistration : IStartupRegistration
{
    public bool IsEnabled { get; private set; }

    public int Changes { get; private set; }

    public void Set(bool enabled)
    {
        IsEnabled = enabled;
        Changes++;
    }
}
