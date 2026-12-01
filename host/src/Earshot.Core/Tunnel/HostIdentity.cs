using System.Security.Cryptography;
using System.Text;

namespace Earshot.Core.Tunnel;

/// <summary>
/// The key of this PC. Its public half goes in the QR, so the phone knows who it is talking to: the PC signs its answer, which
/// carries the fingerprint of the encryption of the connection, and the phone refuses an answer that it did not sign. The
/// server that introduces them can then read nothing, nor pretend to be the PC. The name of the room in that server comes from
/// the key too, and only the owner of the key can take it.
/// </summary>
public sealed class HostIdentity : IDisposable
{
    private const int RoomLength = 22;
    private readonly ECDsa _key;

    private HostIdentity(ECDsa key)
    {
        _key = key;
        PublicKey = key.ExportSubjectPublicKeyInfo();
        Room = Base64Url(SHA256.HashData(PublicKey))[..RoomLength];
    }

    /// <summary>Public key in SubjectPublicKeyInfo form, what WebCrypto imports as "spki".</summary>
    public byte[] PublicKey { get; }

    /// <summary>Name of the room of this PC in the introduction server.</summary>
    public string Room { get; }

    public static HostIdentity Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>Reads the key from a PEM file, or creates it there. Only this Windows user can read the data folder.</summary>
    public static HostIdentity LoadOrCreate(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                var key = ECDsa.Create();
                key.ImportFromPem(File.ReadAllText(path));
                return new HostIdentity(key);
            }
            catch (Exception e) when (e is ArgumentException or CryptographicException)
            {
                // A broken file: a new key means pairing the phones again, which is better than not starting.
            }
        }
        var identity = Create();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, identity._key.ExportPkcs8PrivateKeyPem());
        return identity;
    }

    /// <summary>ECDSA P-256 with SHA-256, in the format of WebCrypto (r and s, 64 bytes), in base64url.</summary>
    public string Sign(string text) =>
        Base64Url(_key.SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    public bool Verify(string text, string signature) =>
        _key.VerifyData(Encoding.UTF8.GetBytes(text), FromBase64Url(signature), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public void Dispose() => _key.Dispose();

    public static string Base64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string text)
    {
        var base64 = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '='));
    }
}
