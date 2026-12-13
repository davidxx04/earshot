using System.Runtime.InteropServices;
using Earshot.Core.Remote;

namespace Earshot.Host.Remote;

/// <summary>
/// Tells whether the keyboard focus of a window is in a place to write, so the phone can show its keyboard by itself. First the
/// caret, which classic controls, browsers and most programs show; then UI Automation, for the controls without one.
/// </summary>
internal sealed class TextFocus(nint window)
{
    private const int ProcessIdProperty = 30002;
    private const int ControlTypeProperty = 30003;
    private const int IsValuePatternAvailableProperty = 30043;
    private const int ValueIsReadOnlyProperty = 30046;

    private IUIAutomation? _automation;

    /// <summary>Slow when the program does not answer: call it out of the way.</summary>
    public bool IsWriting()
    {
        var thread = Native.GetWindowThreadProcessId(window, out var process);
        var info = new Native.GuiThreadInfo { Size = (uint)Marshal.SizeOf<Native.GuiThreadInfo>() };
        if (thread == 0 || Native.GetGUIThreadInfo(thread, ref info) == 0)
        {
            return false;
        }
        if (info.Caret != 0 && Native.GetAncestor(info.Caret, Native.GaRoot) == window)
        {
            return true;
        }
        if (info.Focus == 0 || Native.GetAncestor(info.Focus, Native.GaRoot) != window || TextField.AsksOnlyTheCaret(ClassName(info.Focus)))
        {
            return false;
        }
        return AskAutomation(process);
    }

    private bool AskAutomation(uint process)
    {
        try
        {
            _automation ??= (IUIAutomation)new CUIAutomation();
            if (_automation.GetFocusedElement(out var element) != 0 || element is null)
            {
                return false;
            }
            try
            {
                if (Read(element, ProcessIdProperty) is not int owner || owner != process || Read(element, ControlTypeProperty) is not int type)
                {
                    return false;
                }
                bool? readOnly = Read(element, IsValuePatternAvailableProperty) is true ? Read(element, ValueIsReadOnlyProperty) as bool? : null;
                return TextField.IsWritable(type, readOnly);
            }
            finally
            {
                Marshal.ReleaseComObject(element);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static object? Read(IUIAutomationElement element, int property) =>
        element.GetCurrentPropertyValue(property, out var value) == 0 ? value : null;

    private static unsafe string ClassName(nint handle)
    {
        var text = stackalloc char[64];
        var length = Native.GetClassName(handle, text, 64);
        return new string(text, 0, Math.Max(length, 0));
    }

    [ComImport]
    [Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class CUIAutomation;

    // Only the first methods are declared: the order is what matters, and the rest are never called.
    [ComImport]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();

        void CompareRuntimeIds();

        void GetRootElement();

        void ElementFromHandle();

        void ElementFromPoint();

        [PreserveSig]
        int GetFocusedElement(out IUIAutomationElement? element);
    }

    [ComImport]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();

        void GetRuntimeId();

        void FindFirst();

        void FindAll();

        void FindFirstBuildCache();

        void FindAllBuildCache();

        void BuildUpdatedCache();

        [PreserveSig]
        int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
    }
}
