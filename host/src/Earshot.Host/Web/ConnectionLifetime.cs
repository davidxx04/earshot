using Earshot.Core.Auth;

namespace Earshot.Host.Web;

/// <summary>
/// How long a connection of a phone may last: until the phone disconnects, the program closes or the phone is removed.
/// Dispose it when the connection ends.
/// </summary>
public sealed class ConnectionLifetime : IDisposable
{
    private readonly CancellationTokenSource _stop;
    private readonly DeviceRegistry _devices;
    private readonly string _deviceId;

    public ConnectionLifetime(DeviceRegistry devices, string deviceId, CancellationToken aborted, CancellationToken closing)
    {
        _devices = devices;
        _deviceId = deviceId;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(aborted, closing);
        Token = _stop.Token;
        devices.Revoked += OnRevoked;
        // Removed between the check of the request and now: it would never hear of it.
        if (!devices.Exists(deviceId))
        {
            Stop();
        }
    }

    public CancellationToken Token { get; }

    public void Stop()
    {
        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It ended at the same time.
        }
    }

    public void Dispose()
    {
        _devices.Revoked -= OnRevoked;
        _stop.Dispose();
    }

    private void OnRevoked(string deviceId)
    {
        if (deviceId == _deviceId)
        {
            Stop();
        }
    }
}
