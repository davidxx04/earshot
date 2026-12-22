using System.Runtime.InteropServices;
using Earshot.Core.Remote;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Earshot.Host.Remote;

/// <summary>A picture of the client area: BGRA, without padding.</summary>
internal sealed record CapturedImage(int Width, int Height, byte[] Pixels);

/// <summary>
/// Captures one window with Windows.Graphics.Capture. Windows only delivers a frame when the window changes, and the
/// last one is kept until somebody asks for it.
/// </summary>
internal sealed class WindowCapture : IDisposable
{
    private const int Buffers = 2;
    private const int BytesPerPixel = 4;

    /// <summary>
    /// While a window is being restored or resized, frames of the old size still arrive. They would show only a part of it, and the
    /// taps would land in the wrong place. If it goes on for longer than this, the window is strange, and it is shown as it is.
    /// </summary>
    private static readonly TimeSpan MaxMismatch = TimeSpan.FromSeconds(1);

    private static readonly Guid CaptureItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    private readonly Lock _lock = new();
    private readonly TargetWindow _window;
    private readonly ID3D11Device _device;
    private readonly IDirect3DDevice _winrtDevice;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly GraphicsCaptureItem _item;
    private Direct3D11CaptureFrame? _pending;
    private ID3D11Texture2D? _staging;
    private SizeInt32 _poolSize;
    private long? _mismatchSince;
    private bool _disposed;

    public WindowCapture(TargetWindow window)
    {
        _window = window;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null!, out ID3D11Device? device).CheckError();
        _device = device!;
        using (var dxgi = _device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var inspectable));
            _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            Marshal.Release(inspectable);
        }

        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var id = CaptureItemId;
        var itemPointer = interop.CreateForWindow(window.Handle, ref id);
        _item = GraphicsCaptureItem.FromAbi(itemPointer);
        Marshal.Release(itemPointer);
        _item.Closed += (_, _) => Closed?.Invoke();

        _poolSize = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, _poolSize);
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = false;
        HideBorder();
        _pool.FrameArrived += OnFrameArrived;
        _session.StartCapture();
    }

    /// <summary>The window was closed.</summary>
    public event Action? Closed;

    /// <summary>The last change of the window, or null if nothing changed since the last call.</summary>
    public CapturedImage? TakeLatest()
    {
        Direct3D11CaptureFrame? frame;
        lock (_lock)
        {
            frame = _pending;
            _pending = null;
        }
        if (frame is null)
        {
            return null;
        }
        var image = Read(frame);
        if (frame.ContentSize != _poolSize && frame.ContentSize is { Width: > 0, Height: > 0 })
        {
            // The window was resized: from now on, frames of the new size.
            _poolSize = frame.ContentSize;
            _pool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, Buffers, _poolSize);
        }
        else if (image is null && KeepForLater(frame))
        {
            return null;
        }
        frame.Dispose();
        return image;
    }

    /// <summary>
    /// A frame that did not have the whole window is read again on the next call, unless a newer one arrived. A window that
    /// does not change sends no other frame, and after <see cref="MaxMismatch"/> this one is shown as it is.
    /// </summary>
    private bool KeepForLater(Direct3D11CaptureFrame frame)
    {
        lock (_lock)
        {
            if (_disposed || _pending is not null)
            {
                return false;
            }
            _pending = frame;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _pending?.Dispose();
            _pending = null;
        }
        _pool.FrameArrived -= OnFrameArrived;
        _session.Dispose();
        _pool.Dispose();
        _staging?.Dispose();
        _winrtDevice.Dispose();
        _device.Dispose();
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object args)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            if (pool.TryGetNextFrame() is { } frame)
            {
                _pending?.Dispose();
                _pending = frame;
            }
        }
    }

    /// <summary>Copies the client area of the frame to memory.</summary>
    private CapturedImage? Read(Direct3D11CaptureFrame frame)
    {
        var textureId = typeof(ID3D11Texture2D).GUID;
        var access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
        using var texture = new ID3D11Texture2D(access.GetInterface(ref textureId));
        var description = texture.Description;

        // Windows captures the whole window. The phone only sees its content, so 0-1 coordinates map directly.
        var bounds = _window.FrameBounds;
        var client = _window.ClientArea;
        var content = new PixelRect(0, 0, Math.Min((int)description.Width, frame.ContentSize.Width), Math.Min((int)description.Height, frame.ContentSize.Height));
        var crop = new PixelRect(client.Left - bounds.Left, client.Top - bounds.Top, client.Width, client.Height).Intersect(content);
        if (crop.Width < 2 || crop.Height < 2 || !IsComplete(crop, client))
        {
            return null;
        }
        // H.264 needs even sizes.
        crop = crop with { Width = crop.Width & ~1, Height = crop.Height & ~1 };

        var staging = EnsureStaging(description);
        var context = _device.ImmediateContext;
        context.CopyResource(staging, texture);
        var map = context.Map(staging, 0, MapMode.Read);
        try
        {
            var stride = crop.Width * BytesPerPixel;
            var pixels = new byte[stride * crop.Height];
            for (var row = 0; row < crop.Height; row++)
            {
                var source = map.DataPointer + (nint)((crop.Top + row) * (long)map.RowPitch) + crop.Left * BytesPerPixel;
                Marshal.Copy(source, pixels, row * stride, stride);
            }
            return new CapturedImage(crop.Width, crop.Height, pixels);
        }
        finally
        {
            context.Unmap(staging, 0);
        }
    }

    /// <summary>True if the frame has the whole client area.</summary>
    private bool IsComplete(PixelRect crop, PixelRect client)
    {
        if (crop.Width == client.Width && crop.Height == client.Height)
        {
            _mismatchSince = null;
            return true;
        }
        _mismatchSince ??= TimeProvider.System.GetTimestamp();
        return TimeProvider.System.GetElapsedTime(_mismatchSince.Value) > MaxMismatch;
    }

    private ID3D11Texture2D EnsureStaging(Texture2DDescription description)
    {
        if (_staging is { } existing && existing.Description.Width == description.Width && existing.Description.Height == description.Height)
        {
            return existing;
        }
        _staging?.Dispose();
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CPUAccessFlags = CpuAccessFlags.Read;
        description.MiscFlags = ResourceOptionFlags.None;
        return _staging = _device.CreateTexture2D(description);
    }

    /// <summary>The yellow border around the captured window, if this version of Windows lets us hide it.</summary>
    private void HideBorder()
    {
        try
        {
            _session.IsBorderRequired = false;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or InvalidCastException or COMException)
        {
            // It stays. Only a matter of looks.
        }
    }

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, ref Guid id);

        nint CreateForMonitor(nint monitor, ref Guid id);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        nint GetInterface(ref Guid id);
    }
}
