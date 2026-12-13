using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Earshot.Core.Remote;
using Earshot.Host.Infrastructure;
using Earshot.Host.Web;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Remote;

/// <summary>
/// One phone looking at one window, from the moment it opens the view until it closes it. Receives gestures and sends video:
/// captures the window, encodes what changes and lets the phone set the pace.
/// </summary>
internal sealed class RemoteSession : IDisposable
{
    private const int MaxMessageBytes = 16 * 1024;
    private const byte VideoPacket = 1;
    private const byte JpegPacket = 2;
    private const int PacketHeader = 6;
    private const long JpegQuality = 70;
    private const int JpegFramesPerSecond = 8;

    /// <summary>If the first picture does not come (the display has just woken up, for example), the capture is opened again.</summary>
    private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(2);

    private const int MaxCaptureAttempts = 4;

    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(4);
    private static readonly byte[] Ping = Encoding.UTF8.GetBytes("""{"type":"ping"}""");

    /// <summary>The encoder is never restarted more often than this, whatever the phone asks.</summary>
    private static readonly TimeSpan MinEncoderLife = TimeSpan.FromMilliseconds(500);

    private const int MaxEncoderFailures = 5;

    /// <summary>How long a program takes to move its focus after a click, before looking where it went.</summary>
    private static readonly TimeSpan FocusDelay = TimeSpan.FromMilliseconds(300);

    private readonly WebSocket _socket;
    private readonly WindowInfo _info;
    private readonly TargetWindow _window;
    private readonly InputInjector _input;
    private readonly TextFocus _textFocus;
    private readonly SemaphoreSlim _textFocusTurn = new(1, 1);
    private readonly VideoProfile? _profile;
    private readonly string? _ffmpeg;
    private readonly FrameGate _gate;
    private readonly LockWatch _lockScreen;
    private readonly ILogger _logger;
    private readonly Channel<(WebSocketMessageType Type, byte[] Data)> _outgoing =
        Channel.CreateUnbounded<(WebSocketMessageType, byte[])>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop;
    private readonly Lock _encoderLock = new();

    private VideoEncoder? _encoder;
    private CapturedImage? _last;
    private string _announced = "";
    private uint _delivered;
    private VideoQuality _quality;
    private volatile bool _restartEncoder;
    private long _encoderStarted;
    private int _encoderFailures;
    private string _reason = "closed";
    private int _lastTap;

    /// <param name="profile">Null to send JPEG pictures, for browsers without WebCodecs.</param>
    public RemoteSession(
        WebSocket socket, WindowInfo info, VideoProfile? profile, string? ffmpeg, VideoQuality quality, Func<bool> isLocked, TimeProvider clock, ILogger logger,
        CancellationToken cancel)
    {
        _socket = socket;
        _info = info;
        _window = new TargetWindow(info.Handle);
        _input = new InputInjector(_window, logger);
        _textFocus = new TextFocus(info.Handle);
        _profile = profile;
        _ffmpeg = ffmpeg;
        _quality = quality;
        _gate = new FrameGate(clock);
        _lockScreen = new LockWatch(isLocked, clock);
        _logger = logger;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
    }

    /// <summary>Ends the session. The reason reaches the phone.</summary>
    public void Close(string reason)
    {
        _reason = reason;
        _stop.Cancel();
    }

    public async Task RunAsync()
    {
        _window.Prepare();
        SendJson(new { type = "started", title = _info.Title, process = _info.ProcessName });
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = _stop.Token.Register(() => stopped.TrySetResult());
        // Cancelling a read kills the socket, and the reason of the end still has to go through it. So reading has its own token.
        using var abort = new CancellationTokenSource();
        var sending = Task.Run(SendLoopAsync);
        var video = Task.Run(VideoLoopAsync);
        var receiving = ReceiveLoopAsync(abort.Token);

        await Task.WhenAny(receiving, stopped.Task);

        await _stop.CancelAsync();
        await video;
        SendJson(new { type = "closed", reason = _reason });
        _outgoing.Writer.TryComplete();
        await Task.WhenAny(sending, Task.Delay(CloseTimeout));
        await WebServer.CloseAsync(_socket, WebSocketCloseStatus.NormalClosure);
        abort.CancelAfter(CloseTimeout);
        await receiving;
    }

    public void Dispose()
    {
        _stop.Dispose();
        _textFocusTurn.Dispose();
    }

    private async Task ReceiveLoopAsync(CancellationToken abort)
    {
        var buffer = new byte[MaxMessageBytes];
        try
        {
            while (await WebServer.ReceiveTextAsync(_socket, buffer, abort) is { } text)
            {
                if (!_stop.IsCancellationRequested && RemoteMessage.Parse(text) is { } message && !OnMessage(message))
                {
                    return;
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException)
        {
            // Connection lost, or the phone did not answer to the close.
        }
    }

    /// <summary>Returns false when the phone closes the view.</summary>
    private bool OnMessage(RemoteMessage message)
    {
        if (_lockScreen.IsLocked && IsInput(message.Type))
        {
            return true; // it would go to the lock screen, or nowhere
        }
        switch (message.Type)
        {
            case "stop":
                return false;
            case "ack":
                _gate.OnAcknowledged(message.Seq);
                break;
            case "pause":
                _gate.Paused = true;
                break;
            case "resume":
                _gate.Paused = false;
                _restartEncoder = true;
                break;
            case "keyframe":
                _restartEncoder = true;
                break;
            case "quality" or "network":
                _quality = message.VideoQuality;
                break;
            case "tap":
                _input.Click(message.X, message.Y);
                LookForTextField();
                break;
            case "doubleTap":
                _input.DoubleClick(message.X, message.Y);
                LookForTextField();
                break;
            case "longPress":
                _input.RightClick(message.X, message.Y);
                break;
            case "scroll":
                _input.Scroll(message.X, message.Y, message.Dx, message.Dy);
                break;
            case "text" when message.Text is not null:
                _input.Text(message.Text);
                break;
            case "key" when message.Key is not null:
                _input.Key(message.Key);
                break;
        }
        return true;
    }

    /// <summary>After a tap, tells the phone whether it landed where text goes, so it shows or hides its keyboard.</summary>
    private void LookForTextField()
    {
        var tap = Interlocked.Increment(ref _lastTap);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FocusDelay, _stop.Token);
                await _textFocusTurn.WaitAsync(_stop.Token);
                try
                {
                    // A newer tap will say it.
                    if (tap == Volatile.Read(ref _lastTap))
                    {
                        var writing = _textFocus.IsWriting();
                        if (tap == Volatile.Read(ref _lastTap) && !_stop.IsCancellationRequested)
                        {
                            SendJson(new { type = "typing", value = writing });
                        }
                    }
                }
                finally
                {
                    _textFocusTurn.Release();
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                // The session has ended.
            }
        });
    }

    private static bool IsInput(string type) => type is "tap" or "doubleTap" or "longPress" or "scroll" or "text" or "key";

    /// <summary>Looks whether Windows is locked, and tells the phone when that changes.</summary>
    private bool IsLocked()
    {
        if (_lockScreen.Changed())
        {
            SendJson(new { type = "locked", value = _lockScreen.IsLocked });
            if (!_lockScreen.IsLocked)
            {
                _window.Prepare();
                _restartEncoder = true;
            }
        }
        return _lockScreen.IsLocked;
    }

    private async Task VideoLoopAsync()
    {
        try
        {
            while (IsLocked())
            {
                await Task.Delay(TimeSpan.FromSeconds(1), _stop.Token);
            }
            for (var attempt = 1; attempt <= MaxCaptureAttempts; attempt++)
            {
                if (await CaptureAsync())
                {
                    return;
                }
                _logger.LogInformation("No picture from the window yet, trying again");
                _window.Prepare();
            }
            Close("noCapture");
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The window cannot be captured");
            Close("noCapture");
        }
        finally
        {
            lock (_encoderLock)
            {
                _encoder?.Dispose();
                _encoder = null;
            }
        }
    }

    /// <summary>Captures until the session ends. False if the first picture did not arrive in time.</summary>
    private async Task<bool> CaptureAsync()
    {
        using var capture = new WindowCapture(_window);
        capture.Closed += () => Close("windowClosed");
        var started = TimeProvider.System.GetTimestamp();
        var rate = _profile is null ? JpegFramesPerSecond : VideoProfile.MaxFramesPerSecond;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / rate));
        while (await timer.WaitForNextTickAsync(_stop.Token))
        {
            if (!_window.Exists)
            {
                Close("windowClosed");
                return true;
            }
            if (IsLocked())
            {
                started = TimeProvider.System.GetTimestamp();
                continue;
            }
            if (_gate.CanSend && capture.TakeLatest() is { } image && !IsSame(image, _last))
            {
                _last = image;
                Encode(image, isNew: true);
            }
            else if (_last is { } last && !_gate.Paused && ShouldRestartEncoder())
            {
                Encode(last, isNew: true);
            }
            else if (_last is { } still && _profile is not null && _gate.ShouldSettle)
            {
                Encode(still, isNew: false);
            }
            if (_last is null && !_gate.Paused && TimeProvider.System.GetElapsedTime(started) > FirstFrameTimeout)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSame(CapturedImage a, CapturedImage? b) =>
        b is not null && a.Width == b.Width && a.Height == b.Height && a.Pixels.AsSpan().SequenceEqual(b.Pixels);

    private bool ShouldRestartEncoder()
    {
        lock (_encoderLock)
        {
            return (_restartEncoder || (_encoder is not null && _encoder.Quality != _quality))
                && TimeProvider.System.GetElapsedTime(_encoderStarted) >= MinEncoderLife;
        }
    }

    private void Encode(CapturedImage image, bool isNew)
    {
        if (_profile is null)
        {
            _restartEncoder = false;
            _gate.OnSent(isNew);
            Announce("jpeg", image.Width, image.Height);
            SendPacket(JpegPacket, isKey: true, ToJpeg(image));
            return;
        }
        lock (_encoderLock)
        {
            if (_encoder is null || _encoder.Width != image.Width || _encoder.Height != image.Height || ShouldRestartEncoder())
            {
                _restartEncoder = false;
                StartEncoder(image, _quality);
            }
            _gate.OnSent(isNew);
            _encoder!.Encode(image.Pixels);
        }
    }

    /// <summary>Starting again is how a key picture is made. It also changes the size and the quality.</summary>
    private void StartEncoder(CapturedImage image, VideoQuality quality)
    {
        _encoder?.Dispose();
        _encoderStarted = TimeProvider.System.GetTimestamp();
        _gate.OnEncoderRestarted(_delivered);
        VideoEncoder? mine = null;
        mine = new VideoEncoder(_ffmpeg!, _profile!, image.Width, image.Height, quality, (frame, codec) => OnEncoded(mine, frame, codec), () => OnEncoderExit(mine), _logger);
        _encoder = mine;
    }

    private void OnEncoded(VideoEncoder? encoder, VideoFrame frame, string codec)
    {
        lock (_encoderLock)
        {
            if (encoder is null || encoder != _encoder)
            {
                return; // late pictures of a previous encoder
            }
            _encoderFailures = 0;
            var (width, height) = VideoProfile.OutputSize(encoder.Width, encoder.Height, encoder.Quality);
            Announce(codec, width, height);
            SendPacket(VideoPacket, frame.IsKey, frame.Data);
        }
    }

    private void OnEncoderExit(VideoEncoder? encoder)
    {
        lock (_encoderLock)
        {
            if (encoder is not null && encoder != _encoder)
            {
                return;
            }
            if (++_encoderFailures >= MaxEncoderFailures)
            {
                Close("noEncoder");
                return;
            }
            _logger.LogWarning("The video encoder ended, starting it again");
            _restartEncoder = true;
        }
    }

    /// <summary>Tells the phone how to decode what comes next, when it changes.</summary>
    private void Announce(string codec, int width, int height)
    {
        var description = $"{codec} {width}x{height}";
        if (description != _announced)
        {
            _announced = description;
            SendJson(new { type = "config", codec, width, height });
        }
    }

    /// <summary>1 byte of kind, 1 of flags (1 = key), 4 with the number of the picture, and the picture.</summary>
    private void SendPacket(byte kind, bool isKey, byte[] data)
    {
        var packet = new byte[PacketHeader + data.Length];
        packet[0] = kind;
        packet[1] = isKey ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(2), ++_delivered);
        data.CopyTo(packet, PacketHeader);
        _outgoing.Writer.TryWrite((WebSocketMessageType.Binary, packet));
    }

    private void SendJson(object message) =>
        _outgoing.Writer.TryWrite((WebSocketMessageType.Text, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, WebServer.Json))));

    private async Task SendLoopAsync()
    {
        try
        {
            while (await NextAsync() is { } message)
            {
                await _socket.SendAsync(message.Data, message.Type, true, CancellationToken.None);
            }
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            await _stop.CancelAsync();
        }
    }

    /// <summary>
    /// The next message, or a ping if there is nothing to say for a while, so the phone can tell a window that does not change
    /// from a dead connection. Null at the end.
    /// </summary>
    private async Task<(WebSocketMessageType Type, byte[] Data)?> NextAsync()
    {
        var waiting = _outgoing.Reader.WaitToReadAsync().AsTask();
        if (await Task.WhenAny(waiting, Task.Delay(PingInterval)) != waiting)
        {
            return (WebSocketMessageType.Text, Ping);
        }
        return await waiting && _outgoing.Reader.TryRead(out var message) ? message : null;
    }

    private static byte[] ToJpeg(CapturedImage image)
    {
        var pin = GCHandle.Alloc(image.Pixels, GCHandleType.Pinned);
        try
        {
            using var bitmap = new Bitmap(image.Width, image.Height, image.Width * 4, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
            return ImageEncoding.ToJpeg(bitmap, JpegQuality);
        }
        finally
        {
            pin.Free();
        }
    }
}
