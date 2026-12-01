using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using DataChannelDotnet;
using DataChannelDotnet.Bindings;
using DataChannelDotnet.Impl;
using Earshot.Core.Tunnel;

namespace Earshot.Host.Peers;

/// <summary>
/// One data channel, with whole messages in both directions (see <see cref="TunnelFrames"/>). The events of the channel come on
/// threads of the WebRTC library, which must not wait, so what arrives is queued and read with <see cref="Messages"/>.
/// </summary>
internal sealed class TunnelChannel
{
    /// <summary>The biggest message accepted from a phone: an order or a request, never more.</summary>
    private const int MaxIncoming = 256 * 1024;

    private readonly IRtcDataChannel _channel;
    private readonly Reassembler _reassembler = new(MaxIncoming);
    private readonly Channel<(byte[] Data, bool Text)> _received = Channel.CreateUnbounded<(byte[], bool)>(new() { SingleReader = true });
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _sending = new();

    private readonly SignalSwitch _signal;

    /// <summary>Must be called inside the event that announces the channel, so that nothing it receives is lost.</summary>
    public TunnelChannel(IRtcDataChannel channel, SignalSwitch signal)
    {
        _channel = channel;
        _signal = signal;
        Label = channel.Label;
        channel.OnBinaryReceivedSafe += (_, message) => Receive(message.Data);
        channel.OnClose += _ => Finish();
        channel.OnError += (_, _) => Finish();
    }

    public string Label { get; }

    public ChannelReader<(byte[] Data, bool Text)> Messages => _received.Reader;

    /// <summary>Completes when the channel closes, from either side.</summary>
    public Task Closed => _closed.Task;

    public bool IsOpen => _channel.IsOpen && !_closed.Task.IsCompleted;

    /// <summary>Bytes waiting to be sent. Grows when the network is slower than what is sent.</summary>
    public long Buffered
    {
        get
        {
            try
            {
                return _channel is RtcDataChannel channel ? Math.Max(0, Rtc.rtcGetBufferedAmount(ChannelId(channel))) : 0;
            }
            catch (Exception e) when (e is MissingFieldException or EntryPointNotFoundException)
            {
                return 0;
            }
        }
    }

    public bool Send(ReadOnlyMemory<byte> data, bool text)
    {
        if (_signal.Lost)
        {
            return true;
        }
        lock (_sending)
        {
            try
            {
                foreach (var fragment in TunnelFrames.Split(data, text))
                {
                    if (!_channel.IsOpen)
                    {
                        return false;
                    }
                    _channel.Send(fragment);
                }
                return true;
            }
            catch (Exception)
            {
                Finish();
                return false;
            }
        }
    }

    public bool SendText(string text) => Send(Encoding.UTF8.GetBytes(text), text: true);

    public void Close()
    {
        try
        {
            (_channel as IDisposable)?.Dispose();
        }
        catch (Exception)
        {
            // Already gone.
        }
        Finish();
    }

    private void Receive(ReadOnlySpan<byte> fragment)
    {
        if (_signal.Lost)
        {
            return;
        }
        try
        {
            if (_reassembler.Add(fragment, out var message, out var text))
            {
                _received.Writer.TryWrite((message, text));
            }
        }
        catch (InvalidDataException)
        {
            // A phone that sends something this big is not following the protocol.
            Close();
        }
    }

    private void Finish()
    {
        _received.Writer.TryComplete();
        _closed.TrySetResult();
    }

    /// <summary>The handle of the channel in the native library, which the wrapper does not show.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_channelId")]
    private static extern ref int ChannelId(RtcDataChannel channel);
}

/// <summary>
/// For the tests, in safe mode only: the signal is lost the way it really is lost. Nothing is closed, nothing more arrives, and
/// new phones get no answer.
/// </summary>
internal sealed class SignalSwitch
{
    public volatile bool Lost;
}
