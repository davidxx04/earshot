using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace Earshot.Host.Setup;

/// <summary>Reads the rules of the Windows firewall through its COM interface, which needs no administrator rights.</summary>
internal static class Firewall
{
    private const int Inbound = 1;
    private const int Allow = 1;

    /// <summary>True when a rule with this name lets anything in for this program.</summary>
    public static bool AllowsInbound(string ruleName, string program)
    {
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type)
            {
                return false;
            }
            dynamic policy = Activator.CreateInstance(type)!;
            foreach (dynamic rule in policy.Rules)
            {
                if ((string)rule.Name == ruleName && (int)rule.Direction == Inbound && (int)rule.Action == Allow && (bool)rule.Enabled
                    && string.Equals((string?)rule.ApplicationName, program, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidCastException)
        {
            // Without an answer, the step offers to add the rule, which does no harm.
        }
        return false;
    }
}
