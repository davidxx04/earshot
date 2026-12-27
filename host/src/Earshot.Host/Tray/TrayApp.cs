using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Earshot.Host.Infrastructure;
using Microsoft.Win32;

namespace Earshot.Host.Tray;

/// <summary>The icon next to the clock. It shows the state and gives access to the rest.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int RefreshMilliseconds = 1000;

    private readonly HostApp _host;
    private readonly NotifyIcon _icon = new();
    private readonly Icon _idle = LoadIcon("tray-idle");
    private readonly Icon _listening = LoadIcon("tray-listening");
    private readonly Icon _remote = LoadIcon("tray-remote");
    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _pause = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = RefreshMilliseconds };

    private TrayApp(HostApp host)
    {
        _host = host;
        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Connect a phone", null, (_, _) => OpenPanel("phone"));
        menu.Items.Add("Open Earshot", null, (_, _) => OpenPanel(""));
        menu.Items.Add(_pause);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        _pause.Click += (_, _) =>
        {
            _host.Audio.Paused = !_host.Audio.Paused;
            _host.State.Notify();
            Refresh();
        };

        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => OpenPanel("");
        _timer.Tick += (_, _) =>
        {
            // A new version took over: it waits for this process to end.
            if (_host.Updates.IsRestartRequested)
            {
                ExitThread();
                return;
            }
            Refresh();
        };
        _timer.Start();
        Refresh();
        _icon.Visible = true;

        if (!host.Options.NoBrowser && !host.Config.Read(c => c.Setup.Completed))
        {
            OpenPanel("setup");
        }
    }

    /// <summary>Runs until the user quits. Without a tray, until the process is closed.</summary>
    public static void Run(HostApp host)
    {
        Application.EnableVisualStyles();
        // Windows does not wait long when it shuts down, so the most important thing goes first.
        SystemEvents.SessionEnding += (_, _) => host.Output.Restore();
        if (host.Options.NoTray)
        {
            Application.Run();
            return;
        }
        using var tray = new TrayApp(host);
        Application.Run(tray);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Refresh()
    {
        var listeners = _host.Listeners.Count;
        var remote = _host.RemoteView.IsActive;
        var text = remote ? "Remote view open" : listeners switch { 0 => "Nobody listening", 1 => "1 phone listening", _ => $"{listeners} phones listening" };
        _icon.Icon = remote ? _remote : listeners > 0 ? _listening : _idle;
        _icon.Text = $"Earshot: {text}";
        _status.Text = text;
        _pause.Text = _host.Audio.Paused ? "Resume streaming" : "Pause streaming";
    }

    // With the real runner, because opening a page is harmless and it is also needed in safe mode. In a window of its own, so
    // the panel looks like the program it is.
    private void OpenPanel(string page)
    {
        var url = $"{_host.NewPanelUrl()}{(page.Length > 0 ? $"&{page}" : "")}";
        _ = Task.Run(() => new CommandRunner().OpenWindow(url));
    }

    private static Icon LoadIcon(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"icons/{name}.ico")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }
}
