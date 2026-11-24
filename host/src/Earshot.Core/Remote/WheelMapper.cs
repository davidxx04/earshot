namespace Earshot.Core.Remote;

/// <summary>
/// Turns the movement of a finger into mouse wheel units, in the natural direction: the content follows the finger.
/// Keeps the fractions, so slow movements are not lost.
/// </summary>
public sealed class WheelMapper
{
    /// <summary>One notch of the wheel is 120 units, and most programs move about 100 pixels with it.</summary>
    private const double UnitsPerPixel = 120.0 / 100.0;

    private double _horizontal;
    private double _vertical;

    /// <param name="dx">Movement as a fraction of the width of the window.</param>
    /// <param name="dy">Movement as a fraction of its height.</param>
    /// <param name="clientArea">Physical pixels.</param>
    /// <param name="scale">DPI scale of the window: 1.25 for 125 %.</param>
    /// <returns>Wheel units. Vertical is positive away from the user, as Windows defines it.</returns>
    public (int Horizontal, int Vertical) Add(double dx, double dy, PixelRect clientArea, double scale)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || !(scale > 0))
        {
            return (0, 0);
        }
        // A finger cannot move further than the window in one event.
        _horizontal -= Math.Clamp(dx, -1, 1) * clientArea.Width / scale * UnitsPerPixel;
        _vertical += Math.Clamp(dy, -1, 1) * clientArea.Height / scale * UnitsPerPixel;
        var result = ((int)_horizontal, (int)_vertical);
        _horizontal -= result.Item1;
        _vertical -= result.Item2;
        return result;
    }

    public void Reset() => _horizontal = _vertical = 0;
}
