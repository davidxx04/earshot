using System.Collections.Concurrent;
using System.Diagnostics;
using Earshot.Core.Config;
using Earshot.Core.Media;
using Earshot.Host.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace Earshot.Tests.Host;

/// <summary>
/// The Windows media controls, against a player of our own. Real media apps may be open on this PC: every order checks first
/// that the session belongs to the test player.
/// </summary>
public sealed class SystemMediaTests : IAsyncLifetime
{
    private const string PlayerName = "Earshot.TestPlayer";

    private readonly string _folder = Directory.CreateTempSubdirectory("earshot-smtc-").FullName;
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly CoverCache _covers = new(NullLogger<CoverCache>.Instance);
    private Process _player = null!;
    private SystemMediaController _controller = null!;
    private ConfigStore _config = null!;

    public async Task InitializeAsync()
    {
        _player = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, PlayerName + ".exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        _player.OutputDataReceived += (_, e) => _lines.Enqueue(e.Data ?? "");
        _player.BeginOutputReadLine();

        _config = new ConfigStore(Path.Combine(_folder, "config.json"));
        _controller = new SystemMediaController(_config, _covers, NullLogger<SystemMediaController>.Instance, rememberEarshot: true);
        await _controller.StartAsync();
        await TestHost.EventuallyAsync(() => _controller.Sessions.Any(IsOurs), "session of the test player", TimeSpan.FromSeconds(20));
        _controller.SelectSession(_controller.Sessions.First(IsOurs).Id);
        await TestHost.EventuallyAsync(() => _controller.Current is { Title: "Night Train Home", State: PlaybackState.Playing }, "playing");
    }

    public async Task DisposeAsync()
    {
        _controller.Dispose();
        _covers.Dispose();
        _player.StandardInput.Close();
        if (!_player.WaitForExit(3000))
        {
            _player.Kill();
        }
        await _player.WaitForExitAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Reads_and_controls_the_pinned_session()
    {
        Assert.Equal("system", _controller.Current.Source);
        Assert.Equal("The Quiet Platforms", _controller.Current.Artist);
        Assert.True(_controller.Current.Can.PlayPause);
        Assert.True(_controller.Current.Can.Next);
        Assert.False(_controller.Current.Can.Like);
        Assert.Contains(_controller.Sessions, s => s.Selected && IsOurs(s));

        await ExecuteAsync(MediaCommandType.Pause);
        await TestHost.EventuallyAsync(() => _controller.Current.State == PlaybackState.Paused, "paused");
        Assert.Contains("state Paused", _lines);

        await ExecuteAsync(MediaCommandType.Play);
        await TestHost.EventuallyAsync(() => _controller.Current.State == PlaybackState.Playing, "playing again");

        await ExecuteAsync(MediaCommandType.Next);
        await TestHost.EventuallyAsync(() => _controller.Current.Title == "Salt on the Window", "next track");
        Assert.Contains("item 1", _lines);
    }

    [Fact]
    public void The_pinned_session_is_remembered_by_its_app_id()
    {
        var saved = new ConfigStore(_config.Path).Read(c => c.Playback.PinnedSession);
        Assert.Contains(PlayerName, saved);
        _controller.SelectSession(null);
        Assert.Null(_config.Read(c => c.Playback.PinnedSession));
    }

    [Fact]
    public async Task The_app_that_played_is_remembered_with_its_exe_so_the_phone_can_open_it()
    {
        static bool IsOursApp(PlayerApp p) => p.Id.Contains(PlayerName, StringComparison.OrdinalIgnoreCase);
        await TestHost.EventuallyAsync(() => _config.Read(c => c.Playback.RecentPlayers.Any(IsOursApp)), "remembered");
        var saved = new ConfigStore(_config.Path).Read(c => c.Playback.RecentPlayers);
        var player = Assert.Single(saved, IsOursApp);
        Assert.Equal("Earshot.TestPlayer", player.Name); // the name its exe gives itself
        Assert.Equal(_player.MainModule!.FileName, player.Path, ignoreCase: true);
        Assert.Contains(_controller.Recent, p => p.Id == player.Id && p.Name == player.Name);
    }

    private static bool IsOurs(MediaSessionInfo session) => session.Id.Contains(PlayerName, StringComparison.OrdinalIgnoreCase);

    private Task ExecuteAsync(MediaCommandType command)
    {
        Assert.Contains(PlayerName, _config.Read(c => c.Playback.PinnedSession));
        Assert.Equal("TestPlayer", _controller.Current.AppName);
        return _controller.ExecuteAsync(new MediaCommand(command));
    }
}
