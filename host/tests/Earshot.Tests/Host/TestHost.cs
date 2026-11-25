using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Earshot.Host.Audio;
using Earshot.Host.Infrastructure;
using Earshot.Host.Media;
using Earshot.Host.Power;
using Earshot.Host.Setup;
using Earshot.Host.Web;

namespace Earshot.Tests.Host;

/// <summary>
/// The whole host inside the test process, with fakes instead of everything that touches the system, on free ports.
/// The player bridge never uses its real port here.
/// </summary>
public sealed class TestHost : IAsyncDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly string _data = Directory.CreateTempSubdirectory("earshot-test-").FullName;

    private TestHost(TimeProvider? clock, string testSource, bool bridge)
    {
        Commands = new FakeCommandRunner();
        Output = new FakeAudioOutputSwitcher();
        Power = new FakePowerManager();
        Startup = new FakeStartupRegistration();
        var options = new HostOptions
        {
            DataDirectory = _data,
            PublicPort = 0,
            AdminPort = 0,
            BridgePort = bridge ? FreePort() : 0,
            TestSource = testSource,
            FakeMedia = true,
            Safe = true,
            NoTray = true,
            NoBrowser = true,
        };
        App = new HostApp(options, new SystemServices
        {
            AudioSources = new TestSourceFactory(testSource),
            Output = Output,
            Power = Power,
            Startup = Startup,
            Commands = Commands,
            Program = new FakeProgramInstaller(),
            IsRestartPending = () => RestartPending,
            Clock = clock ?? TimeProvider.System,
            IsCoverAddressAllowed = _ => true,
            FindTailscale = () => TailscaleExe,
        });
    }

    public HostApp App { get; }
    public FakeCommandRunner Commands { get; }
    public FakeAudioOutputSwitcher Output { get; }
    public FakePowerManager Power { get; }
    public FakeStartupRegistration Startup { get; }
    public string? TailscaleExe { get; set; }
    public bool RestartPending { get; set; }

    public FakeMediaController Media => (FakeMediaController)App.MediaSessions!;

    /// <summary>Not "localhost": resolving it tries IPv6 first, which takes two seconds to fail.</summary>
    public string PublicUrl => $"http://127.0.0.1:{App.PublicPort}";

    public string AdminUrl => $"http://127.0.0.1:{App.AdminPort}";

    public static async Task<TestHost> StartAsync(TimeProvider? clock = null, string testSource = "silence", bool bridge = false)
    {
        var host = new TestHost(clock, testSource, bridge);
        await host.App.StartAsync();
        return host;
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>A phone that is already paired.</summary>
    public HttpClient CreatePhone(string? token = null)
    {
        var client = new HttpClient(new SocketsHttpHandler { UseCookies = false }) { BaseAddress = new Uri(PublicUrl) };
        client.DefaultRequestHeaders.Add("Cookie", $"{PublicServer.DeviceCookie}={token ?? PairDevice()}");
        client.DefaultRequestHeaders.Add("Origin", PublicUrl);
        return client;
    }

    /// <summary>A client that has not been paired.</summary>
    public HttpClient CreateStranger() => new(new SocketsHttpHandler { UseCookies = false }) { BaseAddress = new Uri(PublicUrl) };

    public HttpClient CreateAdmin()
    {
        var client = new HttpClient { BaseAddress = new Uri(AdminUrl) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", App.AdminToken);
        return client;
    }

    public string PairDevice() => App.Devices.Add("Test phone").Token;

    /// <param name="address">Where Tailscale says that the phone is.</param>
    public async Task<TestSocket> OpenSocketAsync(string path, string? token = null, string? origin = null, string? address = null)
    {
        var socket = new ClientWebSocket();
        if (address is not null)
        {
            socket.Options.SetRequestHeader("X-Forwarded-For", address);
        }
        socket.Options.SetRequestHeader("Cookie", $"{PublicServer.DeviceCookie}={token ?? PairDevice()}");
        socket.Options.SetRequestHeader("Origin", origin ?? PublicUrl);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{App.PublicPort}{path}"), CancellationToken.None);
        return new TestSocket(socket);
    }

    public async Task<JsonElement> ReadStateAsync()
    {
        using var phone = CreatePhone();
        return await phone.GetFromJsonAsync<JsonElement>("/api/state");
    }

    /// <summary>Waits until something becomes true.</summary>
    public static async Task EventuallyAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var end = DateTime.UtcNow + (timeout ?? Patience);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, $"Not reached: {what}");
            await Task.Delay(20);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        try
        {
            Directory.Delete(_data, recursive: true);
        }
        catch (IOException)
        {
            // The log file can take a moment to be released. It is in the temporary folder anyway.
        }
    }
}

/// <summary>A WebSocket client with the few operations the tests need.</summary>
public sealed class TestSocket(ClientWebSocket socket) : IDisposable
{
    private readonly byte[] _buffer = new byte[4 * 1024 * 1024];

    public WebSocket Socket => socket;

    public Task SendAsync(string text) => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Next message, or null when the connection closes.</summary>
    public async Task<(WebSocketMessageType Type, byte[] Data)?> ReceiveAsync(TimeSpan? timeout = null)
    {
        using var cancel = new CancellationTokenSource(timeout ?? TestHost.Patience);
        var length = 0;
        while (true)
        {
            var result = await socket.ReceiveAsync(_buffer.AsMemory(length), cancel.Token);
            length += result.Count;
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            if (result.EndOfMessage)
            {
                return (result.MessageType, _buffer[..length]);
            }
        }
    }

    public async Task<string?> ReceiveTextAsync(TimeSpan? timeout = null) =>
        await ReceiveAsync(timeout) is { } message ? Encoding.UTF8.GetString(message.Data) : null;

    /// <summary>Reads messages until one satisfies a condition.</summary>
    public async Task<JsonElement> WaitForJsonAsync(Func<JsonElement, bool> condition)
    {
        while (true)
        {
            var text = await ReceiveTextAsync() ?? throw new InvalidOperationException("Closed");
            var json = JsonDocument.Parse(text).RootElement.Clone();
            if (condition(json))
            {
                return json;
            }
        }
    }

    public void Dispose() => socket.Dispose();
}
