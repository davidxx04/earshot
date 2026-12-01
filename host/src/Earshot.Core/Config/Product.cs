namespace Earshot.Core.Config;

/// <summary>
/// The name of the program for its folders, its shortcut and its start with Windows, and its default ports. The version that
/// connects over WebRTC is a product of its own while it is being tried, so it can live next to the one that uses Tailscale
/// and both can be compared. Once one of them is chosen, this goes back to "Earshot", 47821 and 47822.
/// </summary>
public static class Product
{
    public const string Name = "Earshot P2P";
    public const int PublicPort = 47831;
    public const int AdminPort = 47832;
}
