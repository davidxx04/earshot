using System.Runtime.InteropServices;

namespace Earshot.Host.Infrastructure;

/// <summary>
/// Earshot is a windowed program, so it has no console of its own. This writes to whoever is reading its output or, if nobody
/// is, to the console it was started from.
/// </summary>
internal static partial class ConsoleOutput
{
    private const int StandardOutput = -11;
    private const int ParentProcess = -1;

    private static readonly TextWriter Writer = Open();

    public static void WriteLine(string text)
    {
        Writer.WriteLine(text);
        Writer.Flush();
    }

    private static TextWriter Open()
    {
        if (GetStdHandle(StandardOutput) is 0 or -1)
        {
            AttachConsole(ParentProcess);
        }
        return new StreamWriter(Console.OpenStandardOutput());
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll")]
    private static partial int AttachConsole(int processId);
}
