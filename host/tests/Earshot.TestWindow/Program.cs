// The window the remote view tests look at: a button, a list, a text box and a pad, over a bigger "sentinel" window that must
// never receive anything. Both write every event they receive to a file, one JSON object per line.
// Usage: Earshot.TestWindow.exe <log file> [--dpi-unaware]
using System.Text.Json;

namespace Earshot.TestWindow;

internal static class Program
{
    private static readonly Lock LogLock = new();
    private static string _logFile = "";

    [STAThread]
    private static void Main(string[] args)
    {
        _logFile = args[0];
        Application.SetHighDpiMode(args.Contains("--dpi-unaware") ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        var sentinel = new Sentinel();
        sentinel.Show();
        Application.Run(new Target());
    }

    public static void Log(object entry)
    {
        lock (LogLock)
        {
            File.AppendAllText(_logFile, JsonSerializer.Serialize(entry) + "\n");
        }
    }
}

/// <summary>Surrounds the target. Any input here means that something was sent outside of it.</summary>
internal sealed class Sentinel : Form
{
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    public Sentinel()
    {
        Text = "Earshot sentinel";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(20, 20, 900, 660);
        BackColor = Color.FromArgb(60, 20, 20);
        TopMost = true;
        ShowInTaskbar = false;
        MouseDown += (_, e) => Program.Log(new { sentinel = "mouse", e.X, e.Y, button = e.Button.ToString() });
        MouseWheel += (_, e) => Program.Log(new { sentinel = "wheel", e.Delta });
        KeyDown += (_, e) => Program.Log(new { sentinel = "key", key = e.KeyCode.ToString() });
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>A tool window is not in the taskbar, so Earshot does not list it either.</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExToolWindow | WsExNoActivate;
            return parameters;
        }
    }
}

internal sealed class Target : Form
{
    private readonly Button _button = new() { Text = "Press me", Bounds = new Rectangle(20, 20, 160, 60) };
    private readonly TextBox _text = new() { Bounds = new Rectangle(20, 100, 260, 30) };
    private readonly ListBox _list = new() { Bounds = new Rectangle(300, 20, 240, 360), IntegralHeight = false };
    private readonly Panel _pad = new() { Bounds = new Rectangle(20, 150, 260, 230), BackColor = Color.FromArgb(30, 90, 120) };
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 33 };

    public Target()
    {
        Text = "Earshot test window";
        StartPosition = FormStartPosition.Manual;
        Location = new Point(160, 110);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(560, 400);
        TopMost = true;
        BackColor = Color.White;
        _list.Items.AddRange(Enumerable.Range(1, 200).Select(i => (object)$"Item {i}").ToArray());
        Controls.AddRange([_button, _text, _list, _pad]);

        _button.Click += (_, _) => Program.Log(new { e = "button" });
        _text.TextChanged += (_, _) => Program.Log(new { e = "text", value = _text.Text });
        _text.KeyDown += (_, e) => Program.Log(new { e = "key", key = e.KeyCode.ToString() });
        _pad.MouseDown += (_, e) => Program.Log(new { e = "pad", button = e.Button.ToString(), clicks = e.Clicks, x = e.X, y = e.Y });
        _pad.MouseDoubleClick += (_, e) => Program.Log(new { e = "padDouble", button = e.Button.ToString() });
        _list.SelectedIndexChanged += (_, _) => Program.Log(new { e = "selected", index = _list.SelectedIndex });
        _list.DoubleClick += (_, _) => Program.Log(new { e = "listDouble", index = _list.SelectedIndex });
        _list.MouseWheel += (_, e) => Program.Log(new { e = "wheel", delta = e.Delta });
        // Something that moves, for the tests that need a lot of changes.
        var tick = 0;
        _animation.Tick += (_, _) => _pad.BackColor = Color.FromArgb(30, 90, 100 + ++tick % 100);

        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Program.Log(new { e = "escape" });
            }
        };
        Shown += (_, _) =>
        {
            Activate();
            _text.Focus();
            Program.Log(new
            {
                e = "ready",
                handle = Handle.ToString(),
                dpi = DeviceDpi,
                client = new[] { ClientSize.Width, ClientSize.Height },
                controls = new { button = Box(_button), text = Box(_text), list = Box(_list), pad = Box(_pad) },
            });
        };
        WatchCommands();
    }

    private static int[] Box(Control control) => [control.Left, control.Top, control.Width, control.Height];

    /// <summary>Orders of the tests, one per line of the standard input.</summary>
    private void WatchCommands() => new Thread(() =>
    {
        while (Console.In.ReadLine() is { } line)
        {
            BeginInvoke(() => Run(line));
        }
    })
    { IsBackground = true }.Start();

    private void Run(string command)
    {
        switch (command)
        {
            case "animate":
                _animation.Start();
                break;
            case "still":
                _animation.Stop();
                _pad.BackColor = Color.FromArgb(30, 90, 120);
                break;
            case "red":
                _pad.BackColor = Color.Red;
                break;
            case "grow":
                ClientSize = new Size(660, 480);
                break;
            case "shrink":
                ClientSize = new Size(560, 400);
                break;
            case "minimize":
                WindowState = FormWindowState.Minimized;
                break;
            case "offscreen":
                Location = new Point(-20000, -20000);
                break;
            case "clear":
                _text.Clear();
                break;
            case "close":
                Close();
                break;
        }
        Program.Log(new { e = "did", command });
    }
}
