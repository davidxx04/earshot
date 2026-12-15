using Earshot.Core.Remote;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Remote;

/// <summary>
/// Sends mouse and keyboard input to one window, and only to it: a point outside of its client area, or covered by another
/// window, is ignored, and so is the keyboard if the window is not in the foreground.
/// </summary>
internal sealed unsafe class InputInjector(TargetWindow window, ILogger logger)
{
    private const uint TypeMouse = 0;
    private const uint TypeKeyboard = 1;
    private const uint Move = 0x0001;
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;
    private const uint Wheel = 0x0800;
    private const uint HorizontalWheel = 0x1000;
    private const uint VirtualDesk = 0x4000;
    private const uint Absolute = 0x8000;
    private const uint KeyUp = 0x0002;
    private const uint Unicode = 0x0004;

    private static readonly Dictionary<string, ushort> Keys = new() { ["Enter"] = 0x0D, ["Backspace"] = 0x08, ["Escape"] = 0x1B };

    private readonly WheelMapper _wheel = new();

    public bool Click(double x, double y) => AtPoint(x, y, LeftDown, LeftUp);

    public bool DoubleClick(double x, double y) => AtPoint(x, y, LeftDown, LeftUp, LeftDown, LeftUp);

    public bool RightClick(double x, double y) => AtPoint(x, y, RightDown, RightUp);

    public bool Scroll(double x, double y, double dx, double dy)
    {
        if (Locate(x, y) is not { } point)
        {
            _wheel.Reset();
            return false;
        }
        var (horizontal, vertical) = _wheel.Add(dx, dy, window.ClientArea, window.Scale);
        var inputs = new List<Native.Input> { MoveTo(point) };
        if (vertical != 0)
        {
            inputs.Add(Mouse(Wheel, vertical));
        }
        if (horizontal != 0)
        {
            inputs.Add(Mouse(HorizontalWheel, horizontal));
        }
        return inputs.Count == 1 || Send(inputs);
    }

    public bool Text(string text)
    {
        if (!window.BringToFront() || IsMenuOpen())
        {
            return false;
        }
        var inputs = new List<Native.Input>();
        foreach (var c in text)
        {
            if (c == '\n')
            {
                AddKey(inputs, Keys["Enter"]);
            }
            else if (!char.IsControl(c))
            {
                inputs.Add(Keyboard(0, c, Unicode));
                inputs.Add(Keyboard(0, c, Unicode | KeyUp));
            }
        }
        return Send(inputs);
    }

    public bool Key(string name)
    {
        // Escape closes a menu; anything else in a menu could choose one of its items.
        if (!Keys.TryGetValue(name, out var key) || !window.BringToFront() || (name != "Escape" && IsMenuOpen()))
        {
            return false;
        }
        var inputs = new List<Native.Input>();
        AddKey(inputs, key);
        return Send(inputs);
    }

    /// <summary>
    /// A menu of the window is open (a long press opens one). Menus are windows of their own, so the phone does not see them,
    /// and a letter typed there picks an item: "p" would paste what the PC has copied, a password say, where the phone sees it.
    /// </summary>
    private bool IsMenuOpen()
    {
        var info = new Native.GuiThreadInfo { Size = (uint)sizeof(Native.GuiThreadInfo) };
        var thread = Native.GetWindowThreadProcessId(window.Handle, out _);
        return thread != 0 && Native.GetGUIThreadInfo(thread, ref info) && (info.Flags & Native.GuiMenuModes) != 0;
    }

    private bool AtPoint(double x, double y, params uint[] buttons)
    {
        if (Locate(x, y) is not { } point)
        {
            return false;
        }
        // All in one call, so nothing can get in between.
        return Send([MoveTo(point), .. buttons.Select(b => Mouse(b, 0))]);
    }

    /// <summary>The pixel of a point, only if it is safe to use it.</summary>
    private (int X, int Y)? Locate(double x, double y)
    {
        if (CoordinateMapper.ToPixels(x, y, window.ClientArea) is null || !window.BringToFront())
        {
            return null;
        }
        // It may have moved when it came to the front.
        if (CoordinateMapper.ToPixels(x, y, window.ClientArea) is not { } point)
        {
            return null;
        }
        if (!window.IsAt(point.X, point.Y))
        {
            logger.LogInformation("Input ignored: another window covers that point");
            return null;
        }
        return point;
    }

    private static Native.Input MoveTo((int X, int Y) point)
    {
        var (x, y) = CoordinateMapper.ToAbsolute(point.X, point.Y, Native.VirtualDesktop);
        var input = Mouse(Move | Absolute | VirtualDesk, 0);
        input.Data.Mouse.X = x;
        input.Data.Mouse.Y = y;
        return input;
    }

    private static Native.Input Mouse(uint flags, int data) =>
        new() { Type = TypeMouse, Data = { Mouse = new Native.MouseInput { Flags = flags, Data = data } } };

    private static Native.Input Keyboard(ushort key, ushort scan, uint flags) =>
        new() { Type = TypeKeyboard, Data = { Keyboard = new Native.KeyboardInput { VirtualKey = key, Scan = scan, Flags = flags } } };

    private static void AddKey(List<Native.Input> inputs, ushort key)
    {
        inputs.Add(Keyboard(key, 0, 0));
        inputs.Add(Keyboard(key, 0, KeyUp));
    }

    private bool Send(List<Native.Input> inputs)
    {
        if (inputs.Count == 0)
        {
            return true;
        }
        var array = inputs.ToArray();
        fixed (Native.Input* pointer = array)
        {
            var sent = Native.SendInput((uint)array.Length, pointer, sizeof(Native.Input));
            if (sent != array.Length)
            {
                // Windows blocks input to programs that run as administrator.
                logger.LogWarning("Windows did not accept the input ({Sent} of {Total})", sent, array.Length);
                return false;
            }
        }
        return true;
    }
}
