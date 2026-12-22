namespace Earshot.Core.Remote;

/// <summary>A rectangle in physical pixels of the virtual desktop. Right and bottom are exclusive.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        var left = Math.Max(Left, other.Left);
        var top = Math.Max(Top, other.Top);
        return new PixelRect(left, top, Math.Min(Right, other.Right) - left, Math.Min(Bottom, other.Bottom) - top);
    }
}

/// <summary>Where the content of a window is on the screen.</summary>
public static class WindowArea
{
    /// <summary>
    /// The part of the client area inside the frame of the window. Some windows that draw their own title bar put their
    /// content a pixel past the visible edges once maximized; that pixel is never captured, so it is not shown or tapped.
    /// </summary>
    public static PixelRect Visible(PixelRect client, PixelRect frame)
    {
        var visible = client.Intersect(frame);
        return visible.IsEmpty ? client : visible;
    }
}

/// <summary>
/// Turns the normalized coordinates the phone sends (0 to 1 over the client area of the window) into pixels.
/// The process is per-monitor DPI aware, so window rectangles are already physical pixels and no scale
/// factor takes part: 0.5 is always the middle, whatever the DPI of the monitor.
/// </summary>
public static class CoordinateMapper
{
    /// <summary>Null when the point is outside the window, which means the event must be ignored.</summary>
    public static (int X, int Y)? ToPixels(double x, double y, PixelRect clientArea)
    {
        // The comparison is written so that NaN is rejected too.
        if (!(x >= 0 && x <= 1 && y >= 0 && y <= 1) || clientArea.IsEmpty)
        {
            return null;
        }
        var pixelX = clientArea.Left + Math.Min((int)(x * clientArea.Width), clientArea.Width - 1);
        var pixelY = clientArea.Top + Math.Min((int)(y * clientArea.Height), clientArea.Height - 1);
        return (pixelX, pixelY);
    }

    /// <summary>
    /// Converts a pixel to the 0–65535 range SendInput uses over the whole virtual desktop.
    /// Aims at the center of the pixel, so the rounding done by Windows gives back the same pixel.
    /// </summary>
    public static (int X, int Y) ToAbsolute(int pixelX, int pixelY, PixelRect virtualDesktop)
    {
        var x = ((pixelX - virtualDesktop.Left) * 65536L + 32768L) / virtualDesktop.Width;
        var y = ((pixelY - virtualDesktop.Top) * 65536L + 32768L) / virtualDesktop.Height;
        return ((int)x, (int)y);
    }

    /// <summary>What Windows does with absolute coordinates. Used by the tests.</summary>
    public static (int X, int Y) FromAbsolute(int x, int y, PixelRect virtualDesktop) =>
        ((int)(x * (long)virtualDesktop.Width / 65536) + virtualDesktop.Left,
         (int)(y * (long)virtualDesktop.Height / 65536) + virtualDesktop.Top);
}
