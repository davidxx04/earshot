using System.Security.Cryptography;

namespace Earshot.Core.Update;

/// <summary>
/// Signatures of the published versions. The author signs each Earshot.exe with a private key that never leaves his PC, and
/// Earshot only installs a download whose signature matches one of the public keys it carries. So whoever got hold of the
/// account where the versions are published could not send everybody a program of their own.
/// </summary>
/// <remarks>ECDSA on the P-256 curve over SHA-256. The signature is the 64 bytes of r and s, in Base64.</remarks>
public static class ReleaseSignature
{
    private const DSASignatureFormat Format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation;

    public static string Sign(Stream data, string privateKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, Format));
    }

    /// <summary>True if the signature was made by the private half of one of the keys.</summary>
    public static bool Verify(Stream data, string signature, IEnumerable<string> publicKeysPem)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(signature.Trim());
        }
        catch (FormatException)
        {
            return false;
        }
        foreach (var pem in publicKeysPem)
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            data.Position = 0;
            if (key.VerifyData(data, bytes, HashAlgorithmName.SHA256, Format))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>A new pair of keys, as PEM: the private one to keep secret and the public one to put in <see cref="ReleaseKeys"/>.</summary>
    public static (string PrivatePem, string PublicPem) CreateKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportPkcs8PrivateKeyPem(), key.ExportSubjectPublicKeyInfoPem());
    }
}

/// <summary>How the published versions are numbered: tags like "v0.2.0".</summary>
public static class ReleaseVersion
{
    public static Version? Parse(string? text)
    {
        var trimmed = text?.Trim().TrimStart('v', 'V');
        // Anything after a '-' or a '+' (a pre-release or a build) is not a version this updater installs.
        if (string.IsNullOrEmpty(trimmed) || trimmed.IndexOfAny(['-', '+']) >= 0 || !Version.TryParse(trimmed, out var version))
        {
            return null;
        }
        return Normalize(version);
    }

    /// <summary>Major, minor and patch. The fourth number of a file version is always 0 here.</summary>
    public static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);
}
