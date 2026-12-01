using System.Reflection;
using Earshot.Core.Config;

namespace Earshot.Host.Setup;

/// <summary>Puts Earshot where it stays, whatever folder it was opened from.</summary>
public interface IProgramInstaller
{
    /// <summary>Where Earshot.exe ends up.</summary>
    string Target { get; }

    bool IsInstalled { get; }

    void Install();
}

/// <summary>
/// Copies the exe to the folder of the user and adds it to the Start menu. Otherwise Windows would start it from the downloads
/// folder, until somebody cleans it.
/// </summary>
public sealed class ProgramInstaller : IProgramInstaller
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.Name);

    private static readonly string Shortcut =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{Product.Name}.lnk");

    public string Target => IsSingleFile ? Path.Combine(Folder, "Earshot.exe") : Environment.ProcessPath!;

    /// <summary>A build from source is many files, and it runs from where it is.</summary>
    public bool IsInstalled => !IsSingleFile || IsRunningFromTarget || (File.Exists(Target) && HaveSameContent(Environment.ProcessPath!, Target));

    private static bool IsSingleFile =>
#pragma warning disable IL3000 // Empty in a single file is exactly what is being asked.
        Assembly.GetExecutingAssembly().Location.Length == 0;
#pragma warning restore IL3000

    private bool IsRunningFromTarget => string.Equals(Environment.ProcessPath, Target, StringComparison.OrdinalIgnoreCase);

    public void Install()
    {
        Directory.CreateDirectory(Folder);
        CopyContent(Environment.ProcessPath!, Target);
        CreateShortcut();
    }

    /// <summary>Only the content. The mark of a downloaded file would make Windows ask again every time it starts.</summary>
    internal static void CopyContent(string source, string target)
    {
        var temporary = target + ".new";
        using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var to = File.Create(temporary))
        {
            from.CopyTo(to);
        }
        File.Move(temporary, target, overwrite: true);
    }

    internal static bool HaveSameContent(string a, string b)
    {
        using var first = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var second = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return first.Length == second.Length
            && System.Security.Cryptography.SHA256.HashData(first).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(second));
    }

    private void CreateShortcut()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        var link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Target;
        link.WorkingDirectory = Folder;
        link.Description = "Hear your PC from your phone";
        link.Save();
    }
}

/// <summary>Does nothing to the system. For tests and --safe.</summary>
public sealed class FakeProgramInstaller : IProgramInstaller
{
    public string Target => "Earshot.exe";

    public bool IsInstalled { get; private set; }

    public void Install() => IsInstalled = true;
}
