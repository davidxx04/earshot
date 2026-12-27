using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Earshot.Core.Setup;
using Earshot.Host.Remote;

namespace Earshot.Host.Infrastructure;

public sealed record CommandResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs other programs. The fake version makes sure that tests never do.</summary>
public interface ICommandRunner
{
    /// <param name="exe">Program to run.</param>
    /// <param name="arguments">One item per argument.</param>
    /// <param name="timeout">The program is ended if it takes longer.</param>
    /// <param name="stopWhen">Ends the program early when this returns true for the output so far.</param>
    Task<CommandResult> RunAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout, Func<string, bool>? stopWhen = null);

    /// <summary>
    /// Runs a program as administrator (Windows asks the user) and waits for it. It cannot be ended from here, so after the timeout
    /// it is just no longer waited for.
    /// </summary>
    Task<CommandResult> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout);

    /// <summary>Opens a page or a file with its default program.</summary>
    void Open(string target);
}

public sealed class CommandRunner : ICommandRunner
{
    public async Task<CommandResult> RunAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout, Func<string, bool>? stopWhen = null)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
        };
        var output = new StringBuilder();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnLine(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is null)
            {
                return;
            }
            lock (output)
            {
                output.AppendLine(e.Data);
                if (stopWhen?.Invoke(output.ToString()) == true)
                {
                    stopped.TrySetResult();
                }
            }
        }
        process.OutputDataReceived += OnLine;
        process.ErrorDataReceived += OnLine;

        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return new CommandResult(-1, e.Message);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var exit = process.WaitForExitAsync();
        var first = await Task.WhenAny(exit, stopped.Task, Task.Delay(timeout));
        if (first != exit)
        {
            process.Kill(entireProcessTree: true);
            await exit;
        }
        lock (output)
        {
            return new CommandResult(first == exit ? process.ExitCode : -1, output.ToString());
        }
    }

    public async Task<CommandResult> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exe),
            });
            if (process is not null)
            {
                await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(timeout));
            }
            return new CommandResult(0, "");
        }
        catch (Win32Exception e)
        {
            return new CommandResult(-1, e.Message); // the user said no to the Windows prompt
        }
    }

    /// <summary>
    /// Opens a page of Earshot in a window of its own, or in a tab when no browser of the PC can do that. Waits until the window
    /// is there to give it the icon of Earshot, so it does not go on the thread of the tray.
    /// </summary>
    public void OpenWindow(string url)
    {
        if (PanelWindow.Pick(Browsers.Default(), Browsers.Installed()) is not { } browser)
        {
            Open(url);
            return;
        }
        var before = WindowCatalog.TopLevelWindows();
        try
        {
            Process.Start(new ProcessStartInfo(browser, PanelWindow.Arguments(url)) { UseShellExecute = false })?.Dispose();
        }
        catch (Win32Exception)
        {
            Open(url);
            return;
        }
        PanelTaskbar.MarkNewWindow(before);
    }

    public void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            // There is no program for it.
        }
    }
}

/// <summary>Remembers what it was asked to run, and runs nothing. For tests and --safe.</summary>
public sealed class FakeCommandRunner : ICommandRunner
{
    /// <summary>Command lines, in order.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>Decides the answer to each command line.</summary>
    public Func<string, CommandResult> Answer { get; set; } = _ => new CommandResult(-1, "Not available in safe mode");

    public Task<CommandResult> RunAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout, Func<string, bool>? stopWhen = null) =>
        Record($"{Path.GetFileNameWithoutExtension(exe)} {string.Join(' ', arguments)}");

    public Task<CommandResult> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, TimeSpan timeout) =>
        Record($"elevated {Path.GetFileNameWithoutExtension(exe)} {string.Join(' ', arguments)}".TrimEnd());

    public void Open(string target) => Record($"open {target}");

    private Task<CommandResult> Record(string command)
    {
        lock (Commands)
        {
            Commands.Add(command);
        }
        return Task.FromResult(Answer(command));
    }
}
