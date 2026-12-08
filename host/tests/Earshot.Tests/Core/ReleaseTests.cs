using System.Text;
using Earshot.Core.Update;

namespace Earshot.Tests.Core;

public class ReleaseTests
{
    private static MemoryStream Data(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void A_signed_file_is_accepted_and_a_changed_one_is_not()
    {
        var (privateKey, publicKey) = ReleaseSignature.CreateKeys();
        var signature = ReleaseSignature.Sign(Data("the new version"), privateKey);

        Assert.True(ReleaseSignature.Verify(Data("the new version"), signature, [publicKey]));
        Assert.False(ReleaseSignature.Verify(Data("the new versioN"), signature, [publicKey]));
    }

    [Fact]
    public void Only_the_keys_it_trusts_count()
    {
        var (privateKey, _) = ReleaseSignature.CreateKeys();
        var (_, otherPublic) = ReleaseSignature.CreateKeys();
        var signature = ReleaseSignature.Sign(Data("x"), privateKey);

        Assert.False(ReleaseSignature.Verify(Data("x"), signature, [otherPublic]));
        Assert.False(ReleaseSignature.Verify(Data("x"), signature, []));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64 !")]
    [InlineData("AAAA")]
    public void Broken_signatures_are_refused(string signature)
    {
        var (_, publicKey) = ReleaseSignature.CreateKeys();
        Assert.False(ReleaseSignature.Verify(Data("x"), signature, [publicKey]));
    }

    [Fact]
    public void The_trusted_key_is_a_valid_public_key()
    {
        var key = Assert.Single(ReleaseKeys.Trusted);
        Assert.False(ReleaseSignature.Verify(Data("x"), Convert.ToBase64String(new byte[64]), [key]));
    }

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("0.2.0", "0.2.0")]
    [InlineData("V1.10", "1.10.0")]
    [InlineData("v1.0.0-beta", null)]
    [InlineData("v1.0.0+abc", null)]
    [InlineData("latest", null)]
    [InlineData(null, null)]
    public void Reads_version_tags(string? tag, string? version) => Assert.Equal(version, ReleaseVersion.Parse(tag)?.ToString());

    [Fact]
    public void Compares_versions_without_the_fourth_number()
    {
        Assert.True(ReleaseVersion.IsNewer(new Version(0, 3, 0), new Version(0, 2, 0, 0)));
        Assert.False(ReleaseVersion.IsNewer(new Version(0, 2, 0), new Version(0, 2, 0, 0)));
        Assert.False(ReleaseVersion.IsNewer(new Version(0, 1, 9), new Version(0, 2, 0, 0)));
    }
}
