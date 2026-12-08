namespace Earshot.Core.Update;

/// <summary>
/// Public keys whose signatures Earshot accepts for an update. The private half is kept by the author, outside git: losing it
/// means that installed copies can only be updated by hand. To change keys, publish one version that trusts both.
/// </summary>
public static class ReleaseKeys
{
    public static readonly IReadOnlyList<string> Trusted =
    [
        """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE3WeC4fqB5b+JXlQkq4VWIXwmbb2H
        i+IwyefsIuwo8z0CTCRzlVW4I1ez0XomKw/PoC11tAZtiCGqZ3AZvV1+dg==
        -----END PUBLIC KEY-----
        """,
    ];
}
