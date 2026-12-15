using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Earshot.Host.Setup;

/// <summary>Checks the digital signature of a program before running it.</summary>
internal static partial class Authenticode
{
    private static readonly Guid GenericVerify = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const string SerialNumberOid = "2.5.4.5";
    private const string CountryOid = "2.5.4.6";

    /// <summary>
    /// Who signs a program, by the registration number of the company and its country, as its certificate states them. A name
    /// can be taken by another company that gets a certificate; a registration number cannot.
    /// </summary>
    public sealed record Signer(string Registration, string Country);

    /// <summary>True if Windows trusts the signature and the certificate belongs to <paramref name="signer"/>.</summary>
    public static bool IsSignedBy(string path, Signer signer)
    {
        if (!File.Exists(path) || !IsTrusted(path))
        {
            return false;
        }
        try
        {
#pragma warning disable SYSLIB0057 // The replacement does not read the signer of a program.
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return Names(certificate.SubjectName, signer);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>True if the subject of a certificate states the registration number and country of <paramref name="signer"/>.</summary>
    internal static bool Names(X500DistinguishedName subject, Signer signer)
    {
        var parts = subject.EnumerateRelativeDistinguishedNames().Where(part => !part.HasMultipleElements).ToList();
        string? Field(string oid) => parts.Where(part => part.GetSingleElementType().Value == oid).Select(part => part.GetSingleElementValue()).FirstOrDefault();
        return Field(SerialNumberOid) == signer.Registration && Field(CountryOid) == signer.Country;
    }

    private static bool IsTrusted(string path)
    {
        var pathPointer = Marshal.StringToHGlobalUni(path);
        var file = new FileInfo { Size = (uint)Marshal.SizeOf<FileInfo>(), Path = pathPointer };
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        try
        {
            Marshal.StructureToPtr(file, filePointer, false);
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = 2, // none
                RevocationChecks = 0,
                UnionChoice = 1, // a file
                File = filePointer,
                StateAction = 0,
            };
            var action = GenericVerify;
            return WinVerifyTrust(-1, ref action, ref data) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(filePointer);
            Marshal.FreeHGlobal(pathPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public uint Size;
        public nint Path;
        public nint Handle;
        public nint KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyCallbackData;
        public nint SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public nint File;
        public uint StateAction;
        public nint StateData;
        public nint UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public nint SignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
}
