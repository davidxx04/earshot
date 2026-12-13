namespace Earshot.Core.Remote;

/// <summary>Whether the control with the keyboard focus is one to write in, so the phone shows its keyboard.</summary>
public static class TextField
{
    /// <summary>UI Automation control types.</summary>
    public const int Edit = 50004;

    public const int Document = 50030;

    /// <param name="controlType">The UI Automation control type.</param>
    /// <param name="readOnly">What its value says about being read only, or null if it has no value.</param>
    public static bool IsWritable(int controlType, bool? readOnly) => controlType switch
    {
        Edit => readOnly != true,
        // A page of a browser is a document too, but it is not written in: only one that says it is not read only counts.
        Document => readOnly == false,
        _ => false,
    };

    /// <summary>Some programs (those built on Chromium) only show their controls to UI Automation after turning on all of their
    /// accessibility, which slows them down. Their caret already tells where text goes.</summary>
    public static bool AsksOnlyTheCaret(string focusClass) => focusClass.StartsWith("Chrome_", StringComparison.Ordinal);
}
