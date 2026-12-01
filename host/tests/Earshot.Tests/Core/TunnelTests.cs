using System.Security.Cryptography;
using System.Text;
using Earshot.Core.Tunnel;

namespace Earshot.Tests.Core;

public class TunnelFramesTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 1)]
    [InlineData(TunnelFrames.MaxFragmentData, 1)]
    [InlineData(TunnelFrames.MaxFragmentData + 1, 2)]
    [InlineData(3 * TunnelFrames.MaxFragmentData + 5, 4)]
    public void A_message_goes_and_comes_back_whole(int size, int fragments)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        var parts = TunnelFrames.Split(data, text: false).ToList();
        Assert.Equal(fragments, parts.Count);

        var reassembler = new Reassembler(1 << 20);
        for (var i = 0; i < parts.Count - 1; i++)
        {
            Assert.False(reassembler.Add(parts[i], out _, out _));
        }
        Assert.True(reassembler.Add(parts[^1], out var message, out var text));
        Assert.False(text);
        Assert.Equal(data, message);
    }

    [Fact]
    public void Text_says_so()
    {
        var reassembler = new Reassembler(1024);
        Assert.True(reassembler.Add(TunnelFrames.Split("hola"u8.ToArray(), text: true).Single(), out var message, out var text));
        Assert.True(text);
        Assert.Equal("hola", Encoding.UTF8.GetString(message));
    }

    [Fact]
    public void Messages_follow_one_another()
    {
        var reassembler = new Reassembler(1 << 20);
        foreach (var word in new[] { "one", "two" })
        {
            Assert.True(reassembler.Add(TunnelFrames.Split(Encoding.UTF8.GetBytes(word), text: true).Single(), out var message, out _));
            Assert.Equal(word, Encoding.UTF8.GetString(message));
        }
    }

    [Fact]
    public void A_message_too_big_is_refused_and_forgotten()
    {
        var reassembler = new Reassembler(100);
        var parts = TunnelFrames.Split(new byte[TunnelFrames.MaxFragmentData + 1], text: false).ToList();
        Assert.Throws<InvalidDataException>(() => reassembler.Add(parts[0], out _, out _));
        Assert.True(reassembler.Add(TunnelFrames.Split(new byte[5], text: false).Single(), out var next, out _));
        Assert.Equal(5, next.Length);
    }

    [Fact]
    public void An_empty_fragment_is_refused() =>
        Assert.Throws<InvalidDataException>(() => new Reassembler(10).Add([], out _, out _));

    [Fact]
    public void An_envelope_keeps_header_and_body_apart()
    {
        var message = Envelope.Encode("{\"id\":1}"u8, [1, 2, 3]);
        var (header, body) = Envelope.Decode(message);
        Assert.Equal("{\"id\":1}", Encoding.UTF8.GetString(header.Span));
        Assert.Equal([1, 2, 3], body.ToArray());
    }

    [Theory]
    [InlineData(new byte[] { 0, 0 })]
    [InlineData(new byte[] { 0, 0, 0, 9, 1 })]
    [InlineData(new byte[] { 255, 255, 255, 255 })]
    public void A_broken_envelope_is_refused(byte[] message) =>
        Assert.Throws<InvalidDataException>(() => Envelope.Decode(message));
}

public class HostIdentityTests
{
    [Fact]
    public void The_room_comes_from_the_public_key()
    {
        using var identity = HostIdentity.Create();
        Assert.Equal(22, identity.Room.Length);
        Assert.Equal(HostIdentity.Base64Url(SHA256.HashData(identity.PublicKey))[..22], identity.Room);
    }

    [Fact]
    public void A_signature_proves_the_text()
    {
        using var identity = HostIdentity.Create();
        var signature = identity.Sign("v=0 answer");
        Assert.Equal(64, HostIdentity.FromBase64Url(signature).Length);
        Assert.True(identity.Verify("v=0 answer", signature));
        Assert.False(identity.Verify("v=0 other", signature));
    }

    [Fact]
    public void The_key_is_kept()
    {
        var path = Path.Combine(Path.GetTempPath(), $"earshot-key-{Guid.NewGuid():N}", "peer-key.pem");
        try
        {
            using var first = HostIdentity.LoadOrCreate(path);
            using var second = HostIdentity.LoadOrCreate(path);
            Assert.Equal(first.Room, second.Room);
            Assert.True(second.Verify("x", first.Sign("x")));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void A_broken_key_is_replaced()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"earshot-key-{Guid.NewGuid():N}");
        var path = Path.Combine(folder, "peer-key.pem");
        Directory.CreateDirectory(folder);
        File.WriteAllText(path, "not a key");
        try
        {
            using var identity = HostIdentity.LoadOrCreate(path);
            Assert.Contains("PRIVATE KEY", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 251 })]
    [InlineData(new byte[] { 251, 255 })]
    [InlineData(new byte[] { 251, 255, 191, 0 })]
    public void Base64url_goes_and_comes_back(byte[] data) =>
        Assert.Equal(data, HostIdentity.FromBase64Url(HostIdentity.Base64Url(data)));
}
