using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DataChannelDotnet;
using DataChannelDotnet.Bindings;
using DataChannelDotnet.Data;
using Earshot.Core.Tunnel;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Peers;

/// <summary>
/// How phones reach this PC without a VPN. The PC waits in its room of the introduction server; a phone that wants to connect
/// sends an offer there, the PC answers with its signature, and both open a direct WebRTC connection (through a relay only when
/// the networks in between make it impossible). Everything then goes through that connection (<see cref="PeerTunnel"/>).
/// </summary>
public sealed class PeerGateway : IAsyncDisposable
{
    /// <summary>Where the phone app lives, and its introduction server.</summary>
    public const string DefaultServer = "https://earshot.davinson-webs.workers.dev";

    private const int MaxPeers = 8;
    private const int MaxMessageSize = 256 * 1024;
    private static readonly TimeSpan IceRefresh = TimeSpan.FromHours(1);
    private static readonly string[] FallbackIce = ["stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302"];

    private readonly Uri _server;
    private readonly HostIdentity _identity;
    private readonly Func<int> _publicPort;
    private readonly ILogger _logger;
    private readonly SignalingClient _signaling;
    private readonly HttpClient _local = new(new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    private readonly HttpClient _web = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ConcurrentDictionary<string, PeerTunnel> _peers = new();
    private readonly SemaphoreSlim _iceLock = new(1, 1);
    private readonly Channel<JsonObject> _outbox = Channel.CreateUnbounded<JsonObject>(new() { SingleReader = true });
    private Task? _sending;
    private readonly SignalSwitch _signal = new();
    private string[] _ice = FallbackIce;
    private DateTimeOffset _iceFetched = DateTimeOffset.MinValue;

    public PeerGateway(Uri server, HostIdentity identity, Func<int> publicPort, ILoggerFactory loggers)
    {
        _server = server;
        _identity = identity;
        _publicPort = publicPort;
        _logger = loggers.CreateLogger<PeerGateway>();
        _signaling = new SignalingClient(server, identity, loggers.CreateLogger<SignalingClient>());
        _signaling.Message += OnMessage;
        RtcLog.Initialize(rtcLogLevel.RTC_LOG_WARNING, (level, text) => _logger.LogDebug("WebRTC {Level}: {Text}", level, text));
    }

    public Uri Server => _server;

    public string Room => _identity.Room;

    public string PublicKey => HostIdentity.Base64Url(_identity.PublicKey);

    /// <summary>The introduction server knows this PC, so phones can find it.</summary>
    public bool Online => _signaling.Connected;

    public int Connected => _peers.Count;

    /// <summary>
    /// For the tests: see <see cref="SignalSwitch"/>. When the signal comes back, the connections that were open are as dead as
    /// after changing networks, and the phones have to open new ones.
    /// </summary>
    public bool SignalLost
    {
        get => _signal.Lost;
        set
        {
            _signal.Lost = value;
            if (!value)
            {
                foreach (var peer in _peers.Values)
                {
                    _ = peer.DisposeAsync().AsTask();
                }
            }
        }
    }

    /// <summary>The link of the QR: the app, with the key of this PC and a pairing token after the #, which is never sent anywhere.</summary>
    public string PairingLink(string token) => $"{_server.GetLeftPart(UriPartial.Authority)}/pair#k={PublicKey}&t={token}";

    public void Start()
    {
        _signaling.Start();
        _sending = Task.Run(SendLoopAsync);
    }

    public async ValueTask DisposeAsync()
    {
        _signaling.Message -= OnMessage;
        _outbox.Writer.TryComplete();
        if (_sending is not null)
        {
            await _sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await _signaling.DisposeAsync();
        foreach (var peer in _peers.Values)
        {
            await peer.DisposeAsync();
        }
        _local.Dispose();
        _web.Dispose();
    }

    private void OnMessage(JsonObject message)
    {
        if (_signal.Lost || message["from"]?.GetValue<string>() is not { Length: > 0 and <= 64 } from)
        {
            return;
        }
        switch (message["type"]?.GetValue<string>())
        {
            case "offer" when message["sdp"]?.GetValue<string>() is { } sdp:
                _ = Task.Run(() => AcceptAsync(from, sdp));
                break;
            case "candidate" when message["candidate"]?.GetValue<string>() is { } candidate:
                if (_peers.TryGetValue(from, out var peer))
                {
                    try
                    {
                        peer.Connection.AddRemoteCandidate(new RtcCandidate { Content = candidate, Mid = message["mid"]?.GetValue<string>() ?? "0" });
                    }
                    catch (Exception e)
                    {
                        _logger.LogDebug(e, "Candidate of {Peer} refused", from);
                    }
                }
                break;
        }
    }

    private async Task AcceptAsync(string from, string offer)
    {
        try
        {
            if (_peers.Count >= MaxPeers)
            {
                Send(new JsonObject { ["to"] = from, ["type"] = "error", ["reason"] = "busy" });
                return;
            }
            var configuration = new RtcPeerConfiguration
            {
                IceServers = await IceServersAsync(),
                MaxMessageSize = MaxMessageSize,
                CertificateType = rtcCertificateType.RTC_CERTIFICATE_ECDSA,
            };
            var peer = new PeerTunnel(from, configuration, _local, _publicPort(), _signal, _logger);
            if (_peers.TryRemove(from, out var old))
            {
                await old.DisposeAsync();
            }
            _peers[from] = peer;
            peer.Closed += closed => _peers.TryRemove(new KeyValuePair<string, PeerTunnel>(closed.Peer, closed));
            peer.Connection.OnCandidateSafe += (_, candidate) => Send(new JsonObject
            {
                ["to"] = from,
                ["type"] = "candidate",
                ["candidate"] = candidate.Content,
                ["mid"] = candidate.Mid,
            });
            peer.Connection.OnLocalDescriptionSafe += (_, description) =>
            {
                if (description.Type == RtcDescriptionType.Answer)
                {
                    Send(new JsonObject
                    {
                        ["to"] = from,
                        ["type"] = "answer",
                        ["sdp"] = description.Sdp,
                        ["signature"] = _identity.Sign(description.Sdp),
                    });
                }
            };
            peer.Connection.SetRemoteDescription(new RtcDescription { Sdp = offer, Type = RtcDescriptionType.Offer });
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The offer of a phone could not be answered");
            Send(new JsonObject { ["to"] = from, ["type"] = "error", ["reason"] = "offer" });
        }
    }

    /// <summary>From a callback of the WebRTC library, which must not wait. In order: the answer goes before its candidates.</summary>
    private void Send(JsonObject message) => _outbox.Writer.TryWrite(message);

    private async Task SendLoopAsync()
    {
        await foreach (var message in _outbox.Reader.ReadAllAsync())
        {
            await _signaling.SendAsync(message);
        }
    }

    /// <summary>
    /// STUN servers, and TURN when the introduction server has one: its credentials last a day, so they are asked again every hour.
    /// libdatachannel takes them as URLs with the user and the password inside.
    /// </summary>
    private async Task<string[]> IceServersAsync()
    {
        await _iceLock.WaitAsync();
        try
        {
            if (DateTimeOffset.UtcNow - _iceFetched < IceRefresh)
            {
                return _ice;
            }
            using var response = await _web.GetAsync(new Uri(_server, "/ice"));
            if (response.IsSuccessStatusCode)
            {
                _ice = ParseIce(await response.Content.ReadAsStringAsync());
                _iceFetched = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            _logger.LogDebug(e, "ICE servers not available, using the public ones");
        }
        finally
        {
            _iceLock.Release();
        }
        return _ice;
    }

    internal static string[] ParseIce(string json)
    {
        var servers = new List<string>();
        foreach (var server in JsonNode.Parse(json)?["iceServers"]?.AsArray() ?? [])
        {
            var urls = server?["urls"] switch
            {
                JsonArray array => array.Select(u => u?.GetValue<string>()).OfType<string>().ToList(),
                JsonValue value => [value.GetValue<string>()],
                _ => [],
            };
            var user = server?["username"]?.GetValue<string>();
            var password = server?["credential"]?.GetValue<string>();
            foreach (var url in urls)
            {
                if (url.StartsWith("stun:", StringComparison.Ordinal))
                {
                    servers.Add(url);
                }
                else if ((url.StartsWith("turn:", StringComparison.Ordinal) || url.StartsWith("turns:", StringComparison.Ordinal)) && user is not null && password is not null)
                {
                    var colon = url.IndexOf(':');
                    servers.Add($"{url[..colon]}:{WebUtility.UrlEncode(user)}:{WebUtility.UrlEncode(password)}@{url[(colon + 1)..]}");
                }
            }
        }
        return servers.Count > 0 ? [.. servers] : FallbackIce;
    }
}
