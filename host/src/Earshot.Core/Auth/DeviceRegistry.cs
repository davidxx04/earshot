using Earshot.Core.Config;

namespace Earshot.Core.Auth;

/// <summary>The paired phones. Tokens are only known by the phone, the config keeps their hash.</summary>
public sealed class DeviceRegistry(ConfigStore config, TimeProvider clock)
{
    private const int MaxNameLength = 60;

    /// <summary>LastSeen is only written to disk when it moves by more than this.</summary>
    private static readonly TimeSpan LastSeenPrecision = TimeSpan.FromMinutes(10);

    /// <summary>Raised with the device id after it is revoked.</summary>
    public event Action<string>? Revoked;

    public IReadOnlyList<DeviceRecord> List() => config.Read(c => c.Devices.ToList());

    /// <summary>Registers a phone and returns its token, which is not stored anywhere.</summary>
    public (DeviceRecord Device, string Token) Add(string? name)
    {
        var token = Tokens.New();
        var now = clock.GetUtcNow();
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Phone" : name.Trim();
        var device = new DeviceRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = cleanName.Length > MaxNameLength ? cleanName[..MaxNameLength] : cleanName,
            TokenHash = Tokens.Hash(token),
            PairedAt = now,
            LastSeen = now,
        };
        config.Update(c => c.Devices.Add(device));
        return (device, token);
    }

    /// <summary>Returns the device a token belongs to, or null.</summary>
    public DeviceRecord? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }
        var hash = Tokens.Hash(token);
        var device = config.Read(c => c.Devices.FirstOrDefault(d => Tokens.AreEqual(d.TokenHash, hash)));
        if (device is not null && clock.GetUtcNow() - device.LastSeen > LastSeenPrecision)
        {
            config.Update(_ => device.LastSeen = clock.GetUtcNow());
        }
        return device;
    }

    public bool Exists(string id) => config.Read(c => c.Devices.Any(d => d.Id == id));

    public bool Revoke(string id)
    {
        var removed = false;
        config.Update(c => removed = c.Devices.RemoveAll(d => d.Id == id) > 0);
        if (removed)
        {
            Revoked?.Invoke(id);
        }
        return removed;
    }

    public void RevokeAll()
    {
        foreach (var device in List())
        {
            Revoke(device.Id);
        }
    }
}
