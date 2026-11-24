using Earshot.Host.Infrastructure;
using Earshot.Host.Power;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Earshot.Host.Remote;

/// <summary>The remote view. Placeholder until its milestone.</summary>
public sealed class RemoteViewService(HostApp host, PowerService power) : IDisposable
{
    public event Action? ActiveChanged;

    public bool IsActive => false;

    public string? EncoderName => null;

    public IReadOnlyList<WindowInfo> ListWindows() => [];

    public void Map(WebApplication app, Func<HttpContext, string> deviceId, CancellationToken closing)
    {
        _ = (app, deviceId, closing, host, power);
        ActiveChanged?.Invoke();
    }

    public void Dispose()
    {
    }
}

public sealed record WindowInfo(nint Handle, string ProcessName, string Title);
