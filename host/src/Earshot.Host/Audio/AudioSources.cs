using System.Runtime.InteropServices;
using Earshot.Core.Audio;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Earshot.Host.Audio;

/// <summary>Something that produces 16-bit stereo PCM in real time.</summary>
public interface IAudioSource : IDisposable
{
    int SampleRate { get; }

    /// <summary>Shown in the settings panel.</summary>
    string Description { get; }

    /// <summary>True when the audio also comes out of the speakers (no virtual cable).</summary>
    bool IsLoopback { get; }

    event Action<byte[]>? Data;

    /// <summary>Raised when the source cannot go on (device removed, format changed...). A new one must be created.</summary>
    event Action? Stopped;

    void Start();
}

public interface IAudioSourceFactory
{
    IAudioSource Create();
}

/// <summary>Captures "CABLE Output" if the virtual cable is installed, or else whatever the default output plays.</summary>
public sealed class WasapiSourceFactory(ILogger<WasapiSourceFactory> logger) : IAudioSourceFactory
{
    public IAudioSource Create()
    {
        using var devices = new MMDeviceEnumerator();
        var cable = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.StartsWith("CABLE Output", StringComparison.OrdinalIgnoreCase));
        if (cable is not null)
        {
            return new WasapiSource(cable, isLoopback: false, logger);
        }
        return new WasapiSource(devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia), isLoopback: true, logger);
    }
}

internal sealed class WasapiSource : IAudioSource
{
    private const int BufferMilliseconds = 40;

    private readonly WasapiCapture _capture;
    private readonly string _deviceId;
    private readonly PcmConverter.SampleFormat _format;
    private readonly int _channels;
    private Timer? _deviceWatch;
    private int _stopped;

    public WasapiSource(MMDevice device, bool isLoopback, ILogger logger)
    {
        _deviceId = device.ID;
        IsLoopback = isLoopback;
        Description = device.FriendlyName;
        _capture = isLoopback ? new WasapiLoopbackCapture(device) : new WasapiCapture(device, useEventSync: true, BufferMilliseconds);
        SampleRate = _capture.WaveFormat.SampleRate;
        _channels = _capture.WaveFormat.Channels;
        _format = FormatOf(_capture.WaveFormat);
        _capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded > 0)
            {
                Data?.Invoke(PcmConverter.ToStereo16(e.Buffer.AsSpan(0, e.BytesRecorded), _format, _channels));
            }
        };
        _capture.RecordingStopped += (_, e) =>
        {
            if (e.Exception is not null)
            {
                logger.LogWarning("Audio capture stopped: {Message}", e.Exception.Message);
            }
            RaiseStopped();
        };
    }

    public int SampleRate { get; }
    public string Description { get; }
    public bool IsLoopback { get; }

    public event Action<byte[]>? Data;
    public event Action? Stopped;

    public void Start()
    {
        _capture.StartRecording();
        if (IsLoopback)
        {
            // Follow the default output if the user changes it.
            _deviceWatch = new Timer(_ => CheckDefaultDevice(), null, 2000, 2000);
        }
    }

    public void Dispose()
    {
        _stopped = 1;
        _deviceWatch?.Dispose();
        try
        {
            _capture.StopRecording();
            _capture.Dispose();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // The device is already gone.
        }
    }

    private void CheckDefaultDevice()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID != _deviceId)
            {
                RaiseStopped();
            }
        }
        catch (COMException)
        {
            // No default device right now. Try again in the next tick.
        }
    }

    private void RaiseStopped()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            Stopped?.Invoke();
        }
    }

    private static PcmConverter.SampleFormat FormatOf(WaveFormat format)
    {
        var encoding = format is WaveFormatExtensible extensible ? extensible.ToStandardWaveFormat().Encoding : format.Encoding;
        return (encoding, format.BitsPerSample) switch
        {
            (WaveFormatEncoding.IeeeFloat, 32) => PcmConverter.SampleFormat.Float32,
            (WaveFormatEncoding.Pcm, 16) => PcmConverter.SampleFormat.Int16,
            (WaveFormatEncoding.Pcm, 24) => PcmConverter.SampleFormat.Int24,
            (WaveFormatEncoding.Pcm, 32) => PcmConverter.SampleFormat.Int32,
            _ => throw new NotSupportedException($"Unsupported capture format: {format}"),
        };
    }
}

/// <summary>Synthetic source for tests and development: a 440 Hz tone, or silence (which produces no data at all).</summary>
public sealed class TestSource(string kind) : IAudioSource
{
    private const int TickMilliseconds = 20;

    private readonly Lock _lock = new();
    private Timer? _timer;
    private long _started;
    private long _samplesSent;

    public int SampleRate => 48000;
    public string Description => $"Test source ({kind})";
    public bool IsLoopback => false;

    public event Action<byte[]>? Data;

    public event Action? Stopped
    {
        add { }
        remove { }
    }

    public void Start()
    {
        if (kind == "silence")
        {
            return; // like Windows, which delivers nothing while nothing plays
        }
        _started = TimeProvider.System.GetTimestamp();
        _timer = new Timer(_ => Tick(), null, TickMilliseconds, TickMilliseconds);
    }

    public void Dispose() => _timer?.Dispose();

    private void Tick()
    {
        lock (_lock)
        {
            var due = (long)(TimeProvider.System.GetElapsedTime(_started).TotalSeconds * SampleRate);
            var count = (int)Math.Min(due - _samplesSent, SampleRate);
            if (count <= 0)
            {
                return;
            }
            var buffer = new byte[count * 4];
            for (var i = 0; i < count; i++)
            {
                var value = (short)(Math.Sin(2 * Math.PI * 440 * (_samplesSent + i) / SampleRate) * 10000);
                BitConverter.TryWriteBytes(buffer.AsSpan(i * 4), value);
                BitConverter.TryWriteBytes(buffer.AsSpan(i * 4 + 2), value);
            }
            _samplesSent += count;
            Data?.Invoke(buffer);
        }
    }
}

public sealed class TestSourceFactory(string kind) : IAudioSourceFactory
{
    public IAudioSource Create() => new TestSource(kind);
}
